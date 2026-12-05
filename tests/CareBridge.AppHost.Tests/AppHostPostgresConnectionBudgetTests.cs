using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Azure.Provisioning;
using Azure.Provisioning.AppContainers;
using CareBridge.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The PostgreSQL connection budget (#272, ADR-017): the most connections that every app's pools can open together in
/// Azure fit the Flexible Server's user connections. Computed from the publish model (each app's connection string,
/// replicas, revisions and jobs) and the committed Bicep's SKU, without Azure.
/// </summary>
/// <remarks>
/// The budget counts, for each container app: active revisions (2 in multiple-revision mode: the previous revision keeps
/// running until the deployment retires it, #59) × maximum replicas × pools × <c>Maximum Pool Size</c>; for the migration
/// jobs, which the deployment runs one at a time (scripts/azure/run-migration-jobs.sh), the largest one; every other job
/// (the demo reset, #99, which an operator may start during a deployment) in full; and the connections kept for the
/// operators. An app with several databases counts its pools on each.
/// </remarks>
public sealed partial class AppHostPostgresConnectionBudgetTests
{
    /// <summary>
    /// Maximum and user connections per Flexible Server compute size, from "Limits in Azure Database for PostgreSQL
    /// flexible server" (learn.microsoft.com/azure/postgresql/configure-maintain/concepts-limits, read 2026-12-05):
    /// Azure reserves 15 connections for replication and monitoring.
    /// </summary>
    private static readonly Dictionary<string, (int Max, int User)> ConnectionsPerSku = new(StringComparer.Ordinal)
    {
        ["Standard_B1ms"] = (50, 35),
        ["Standard_B2s"] = (429, 414),
        ["Standard_B2ms"] = (859, 844),
        ["Standard_D2ds_v5"] = (859, 844),
    };

    /// <summary>
    /// How many Npgsql pools each app opens on its connection string. A context API: EF Core's and Wolverine's message
    /// store (BuildingBlocks.Data and .Messaging). A context migrator: EF Core's and the one it builds to create the
    /// Wolverine tables (MessageStoreMigrationStep). The BFF and its migrator: EF Core's only. The demo reset (#99): one
    /// Npgsql data source per database it empties or records its run in. A new PostgreSQL client must be added here, or
    /// the test fails.
    /// </summary>
    private static readonly Dictionary<string, int> PoolsPerApp = new(StringComparer.Ordinal)
    {
        ["care-management"] = 2,
        ["monitoring"] = 2,
        ["coordination"] = 2,
        ["notifications"] = 2,
        ["audit"] = 2,
        ["insights"] = 2,
        ["bff"] = 1,
        ["care-management-migrator"] = 2,
        ["monitoring-migrator"] = 2,
        ["coordination-migrator"] = 2,
        ["notifications-migrator"] = 2,
        ["audit-migrator"] = 2,
        ["insights-migrator"] = 2,
        ["bff-migrator"] = 1,
        ["demo-reset"] = 1,
    };

    /// <summary>The databases of the demo reset (#99): the six context databases and the BFF's.</summary>
    private const int DemoResetDatabases = 7;

    [Fact]
    public async Task PublishModel_AllPoolsTogether_FitTheServersUserConnections()
    {
        await using var appHost = await CreateModelAsync(["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()]);

        var sku = ReadServerSku();
        Assert.True(ConnectionsPerSku.TryGetValue(sku, out var limits), $"Unknown PostgreSQL SKU {sku}: add its connection limits.");

        var clients = await GetPostgresClientsAsync(appHost);
        Assert.Equal(PoolsPerApp.Keys.Order(StringComparer.Ordinal), clients.Keys.Order(StringComparer.Ordinal));

        var breakdown = new StringBuilder();
        var apps = 0;
        var largestMigration = 0;
        var otherJobs = 0;
        foreach (var (name, caps) in clients.OrderBy(client => client.Key, StringComparer.Ordinal))
        {
            var resource = Assert.Single(appHost.Resources, candidate => candidate.Name == name);
            var pools = PoolsPerApp[name];
            var maxPoolSize = caps.Sum();
            if (resource.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>())
            {
                var parallelism = JobParallelism(resource);
                var connections = parallelism * pools * maxPoolSize;
                if (name.EndsWith("-migrator", StringComparison.Ordinal))
                {
                    largestMigration = Math.Max(largestMigration, connections);
                }
                else
                {
                    otherJobs += connections;
                }

                breakdown.Append(CultureInfo.InvariantCulture, $"job {name}: {parallelism} × {pools} × {maxPoolSize} = {connections}\n");
            }
            else
            {
                var (revisions, replicas) = RevisionsAndReplicas(resource);
                var connections = revisions * replicas * pools * maxPoolSize;
                apps += connections;
                breakdown.Append(CultureInfo.InvariantCulture, $"app {name}: {revisions} × {replicas} × {pools} × {maxPoolSize} = {connections}\n");
            }
        }

        var total = apps + largestMigration + otherJobs + CareBridgePostgresConnectionBudget.OperatorConnections;
        breakdown.Append(CultureInfo.InvariantCulture, $"apps {apps} + largest migration {largestMigration} + other jobs {otherJobs} + operators {CareBridgePostgresConnectionBudget.OperatorConnections} = {total}; {sku} allows {limits.User}");
        Assert.True(total <= limits.User, breakdown.ToString());
    }

    [Fact]
    public void Budget_MatchesTheServerSku_AndItsPublishedLimits()
    {
        Assert.Equal(CareBridgePostgresConnectionBudget.ServerSkuName, ReadServerSku());

        var limits = ConnectionsPerSku[CareBridgePostgresConnectionBudget.ServerSkuName];
        Assert.Equal(CareBridgePostgresConnectionBudget.MaxConnections, limits.Max);
        Assert.Equal(CareBridgePostgresConnectionBudget.UserConnections, limits.User);
    }

    [Fact]
    public async Task PublishModel_ContextApis_HaveAtMostTheBudgetedReplicas()
    {
        await using var appHost = await CreateModelAsync(["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()]);

        foreach (var name in PoolsPerApp.Keys.Where(name => !name.EndsWith("-migrator", StringComparison.Ordinal) && name is not "bff" and not "demo-reset"))
        {
            var (revisions, replicas) = RevisionsAndReplicas(Assert.Single(appHost.Resources, resource => resource.Name == name));
            Assert.Equal(2, revisions);
            Assert.Equal(CareBridgePostgresConnectionBudget.ContextApiMaxReplicas, replicas);
        }
    }

    [Fact]
    public async Task RunModel_EveryPool_HasTheSameCapAsInAzure()
    {
        // The performance tests (#91) run the AppHost, so they load the services with the pools they have in Azure.
        await using var runModel = await CreateModelAsync(["--AppHost:IncludeWeb=false"]);
        await using var publishModel = await CreateModelAsync(["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()]);

        var run = await GetPostgresClientsAsync(runModel);
        var publish = await GetPostgresClientsAsync(publishModel);

        Assert.Equal(Describe(publish), Describe(run));
        Assert.Equal([CareBridgePostgresConnectionBudget.ContextApiMaxPoolSize], run["monitoring"]);
        Assert.Equal([CareBridgePostgresConnectionBudget.BffMaxPoolSize], run["bff"]);
        Assert.Equal([CareBridgePostgresConnectionBudget.MigratorMaxPoolSize], run["monitoring-migrator"]);
        Assert.Equal(Enumerable.Repeat(1, DemoResetDatabases), run["demo-reset"]);
    }

    [Fact]
    public void Bicep_EveryPostgresConnectionString_HasAMaximumPoolSize()
    {
        var root = InfraRoot();
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.bicep", SearchOption.AllDirectories))
        {
            foreach (Match value in PostgresConnectionStringValue().Matches(File.ReadAllText(file)))
            {
                count++;
                Assert.Matches(MaxPoolSizeSuffix(), value.Groups["value"].Value);
            }
        }

        // Two names (the connection name and its portable alias) for each database of each PostgreSQL client: one for
        // each of the 14 services and migrators, seven for the demo reset.
        Assert.Equal(2 * (PoolsPerApp.Count - 1 + DemoResetDatabases), count);
    }

    /// <summary>
    /// The apps that connect to a database of the shared server, with the <c>Maximum Pool Size</c> of their connection
    /// string to each database, in the order of the databases' names. Both names Aspire sets
    /// (<c>ConnectionStrings__x-db</c> and <c>ConnectionStrings__x_db</c>) must agree.
    /// </summary>
    private static async Task<Dictionary<string, List<int>>> GetPostgresClientsAsync(IDistributedApplicationTestingBuilder appHost)
    {
        // The databases on the shared server: Flexible Server databases when published, the container's when running.
        var databases = appHost.Resources.OfType<IResourceWithConnectionString>()
            .Where(resource => resource is IResourceWithParent { Parent.Name: CareBridgeHostingExtensions.PostgresServerName })
            .Select(database => database.Name)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(databases);

        var clients = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var resource in appHost.Resources.OfType<IResourceWithEnvironment>())
        {
            var environment = await GetEnvironmentAsync(resource);
            foreach (var database in databases)
            {
                var values = new[] { database, database.Replace('-', '_') }
                    .Select(name => environment.GetValueOrDefault($"ConnectionStrings__{name}"))
                    .OfType<string>()
                    .ToList();
                if (values.Count == 0)
                {
                    continue;
                }

                var caps = values.Select(value =>
                {
                    var match = MaxPoolSizeSuffix().Match(value);
                    Assert.True(match.Success, $"{resource.Name}: the connection string to {database} has no Maximum Pool Size, so each pool may open 100 connections.");
                    return int.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture);
                }).Distinct().ToList();

                var cap = Assert.Single(caps);
                if (!clients.TryAdd(resource.Name, [cap]))
                {
                    clients[resource.Name].Add(cap);
                }
            }
        }

        return clients;
    }

    /// <summary>Each client with its caps, for comparing two models.</summary>
    private static List<string> Describe(Dictionary<string, List<int>> clients) =>
        [.. clients.OrderBy(client => client.Key, StringComparer.Ordinal).Select(client => $"{client.Key}: {string.Join(',', client.Value)}")];

    /// <summary>The active revisions and maximum replicas of a container app, after every customization.</summary>
    private static (int Revisions, int Replicas) RevisionsAndReplicas(IResource resource)
    {
        var app = new ContainerApp("app")
        {
            Configuration = new ContainerAppConfiguration(),
            Template = new ContainerAppTemplate { Scale = new ContainerAppScale() },
        };
        var customizations = resource.Annotations.OfType<AzureContainerAppCustomizationAnnotation>().ToList();
        Assert.NotEmpty(customizations);
        foreach (var customization in customizations)
        {
            customization.Configure(null!, app);
        }

        var revisions = IsLiteral(app.Configuration.ActiveRevisionsMode)
            && app.Configuration.ActiveRevisionsMode.Value == ContainerAppActiveRevisionsMode.Multiple ? 2 : 1;

        // Container Apps allows 10 replicas per revision when maxReplicas is not set.
        var replicas = IsLiteral(app.Template.Scale.MaxReplicas) ? app.Template.Scale.MaxReplicas.Value : 10;
        return (revisions, replicas);
    }

    /// <summary>The replicas one execution of a job runs at once.</summary>
    private static int JobParallelism(IResource resource)
    {
        var job = new ContainerAppJob("job") { Configuration = new ContainerAppJobConfiguration() };
        foreach (var customization in resource.Annotations.OfType<AzureContainerAppJobCustomizationAnnotation>())
        {
            customization.Configure(null!, job);
        }

        var parallelism = job.Configuration.ManualTriggerConfig.Parallelism;
        return IsLiteral(parallelism) ? parallelism.Value : 1;
    }

    private static bool IsLiteral(IBicepValue value) => value.Kind == BicepValueKind.Literal;

    private static async Task<Dictionary<string, string>> GetEnvironmentAsync(IResource resource)
    {
        // The publish operation renders references as expressions ({monitoring-db.connectionString}) instead of resolving
        // them, for a run-mode model as well, so nothing is started.
        var configuration = await ExecutionConfigurationBuilder.Create(resource)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(
                new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish),
                NullLogger.Instance,
                TestContext.Current.CancellationToken);

        Assert.Null(configuration.Exception);
        return configuration.EnvironmentVariables.ToDictionary(variable => variable.Key, variable => variable.Value, StringComparer.Ordinal);
    }

    private static string ReadServerSku()
    {
        var postgres = File.ReadAllText(Path.Combine(InfraRoot(), "postgres", "postgres.bicep"));
        var match = ServerSku().Match(postgres);
        Assert.True(match.Success, "postgres.bicep has no SKU.");
        return match.Groups["sku"].Value;
    }

    private static string InfraRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "infra", "azure");
    }

    private static Task<IDistributedApplicationTestingBuilder> CreateModelAsync(string[] arguments) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(arguments, TestContext.Current.CancellationToken);

    [GeneratedRegex(@";Maximum Pool Size=(?<size>[0-9]+)$")]
    private static partial Regex MaxPoolSizeSuffix();

    [GeneratedRegex(@"name: 'ConnectionStrings__[^']+'\s+value: '(?<value>\$\{postgres_outputs_connectionstring\}[^']*)'")]
    private static partial Regex PostgresConnectionStringValue();

    [GeneratedRegex(@"sku: \{\s+name: '(?<sku>[^']+)'\s+tier: '[^']+'")]
    private static partial Regex ServerSku();
}
