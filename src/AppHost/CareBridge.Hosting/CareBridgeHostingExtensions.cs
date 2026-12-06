using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;
using Azure.Provisioning.AppContainers;

namespace CareBridge.Hosting;

/// <summary>
/// AppHost helpers for the v2 bounded contexts: one shared PostgreSQL 18 server with a database per context
/// (ADR-015), and per context a migration worker that must finish before the context's API starts (#38).
/// </summary>
/// <remarks>
/// The server is modeled as an Azure Database for PostgreSQL Flexible Server that runs as a <c>postgres:18</c> container
/// locally (<c>RunAsContainer</c>): <c>aspire run</c> and the test AppHosts get the same container, databases and
/// generated password as a plain <c>AddPostgres</c>, and <c>aspire publish</c> turns the same declaration into a
/// Flexible Server with one database per context (#57, ADR-017).
/// </remarks>
public static class CareBridgeHostingExtensions
{
    /// <summary>The resource name of the shared PostgreSQL server.</summary>
    public const string PostgresServerName = "postgres";

    /// <summary>The PostgreSQL image tag (ADR-015: PostgreSQL 18).</summary>
    public const string PostgresImageTag = "18";

    /// <summary>
    /// <c>max_connections</c> of the local PostgreSQL container (run mode only). The default, 100, is shared by every
    /// context's API and migrator and the BFF, with two pools per API, and runs out under the performance tests' load.
    /// Since #272 the pools are capped (<see cref="CareBridgePostgresConnectionBudget"/>) and open at most 169
    /// connections here, one replica of each app with every migrator at once; the headroom is kept.
    /// </summary>
    public const int LocalMaxConnections = 400;

    /// <summary>The HTTP endpoint name of a context API.</summary>
    public const string HttpEndpointName = "http";

    /// <summary>The readiness probe path that <c>MapDefaultEndpoints</c> in ServiceDefaults maps.</summary>
    public const string ReadinessPath = "/health/ready";

    /// <summary>
    /// How long one execution of a migration job may run in Azure, in seconds (#59). A migrator that has not finished by
    /// then is stopped and the deployment fails before any app gets a new revision.
    /// </summary>
    public const int MigrationJobTimeoutSeconds = 900;

    /// <summary>
    /// Adds the shared PostgreSQL 18 server, resource <see cref="PostgresServerName"/>: a <c>postgres:18</c> container
    /// when the AppHost runs, an Azure Database for PostgreSQL Flexible Server with Microsoft Entra authentication when
    /// it is published. The container's superuser password is a generated Aspire parameter, never a value in a tracked
    /// file.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="persistData">Keep the container's data in a Docker volume between runs.</param>
    /// <returns>The server resource builder.</returns>
    public static IResourceBuilder<AzurePostgresFlexibleServerResource> AddCareBridgePostgres(this IDistributedApplicationBuilder builder, bool persistData)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var server = builder.AddAzurePostgresFlexibleServer(PostgresServerName);

        // In run mode RunAsContainer replaces the Azure resource in the model with a PostgreSQL container of the same
        // name; the annotation lets AddCareBridgeContext find the Azure resource again from that container.
        return server.RunAsContainer(container =>
        {
            // One server holds every context's database and the BFF's, and each API opens two connection pools (EF Core
            // and Wolverine's message store), so PostgreSQL's default of 100 connections runs out under load: the
            // performance tests (#91) saw "53300: sorry, too many clients already" at 200 observations a second.
            container.WithImageTag(PostgresImageTag)
                .WithArgs("-c", $"max_connections={LocalMaxConnections}")
                .WithAnnotation(new SharedServerAnnotation(server.Resource));
            if (persistData)
            {
                container.WithDataVolume();
            }
        });
    }

    /// <summary>
    /// Adds a bounded context: its database on the shared PostgreSQL server, its migrator and its API.
    /// <list type="bullet">
    /// <item><description>
    /// Database resource <c>{name}-db</c>, PostgreSQL database <c>{name}</c> with hyphens replaced by underscores.
    /// Aspire creates it when the server is ready. The resource name is also the connection name that the context
    /// passes to <c>AddCareBridgeDbContext</c>.
    /// </description></item>
    /// <item><description>
    /// Migrator resource <c>{name}-migrator</c>: references the database, waits for it, applies the migrations, runs
    /// the seeders and exits.
    /// </description></item>
    /// <item><description>
    /// API resource <c>{name}</c> (its service discovery name): references the database and starts only after the
    /// migrator has exited with code 0 (<c>WaitForCompletion</c>). It gets an HTTP endpoint named
    /// <see cref="HttpEndpointName"/> and a health check on <see cref="ReadinessPath"/>.
    /// </description></item>
    /// <item><description>
    /// In Azure (#59) the migrator is a Container Apps job (<see cref="PublishAsMigrationJob"/>) that the deployment runs
    /// before the API gets its new revision, and the API keeps its previous revision for a rollback
    /// (<see cref="PublishWithRevisionRollback"/>).
    /// </description></item>
    /// <item><description>
    /// The API's and the migrator's connection pools are capped (<see cref="CareBridgePostgresConnectionBudget"/>, #272)
    /// once the AppHost calls <see cref="CareBridgePostgresConnectionBudget.ApplyPostgresPoolCaps"/>.
    /// </description></item>
    /// </list>
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="name">The context name in kebab case, for example <c>care-management</c>.</param>
    /// <param name="apiProjectPath">Path of the context's API project, relative to the AppHost directory.</param>
    /// <param name="migratorProjectPath">Path of the context's migrator project, relative to the AppHost directory.</param>
    /// <param name="postgres">
    /// The PostgreSQL server. Defaults to the one named <see cref="PostgresServerName"/>, added with
    /// <see cref="AddCareBridgePostgres"/>.
    /// </param>
    /// <returns>The three resources, for further configuration such as messaging references.</returns>
    public static CareBridgeContextResources AddCareBridgeContext(
        this IDistributedApplicationBuilder builder,
        string name,
        string apiProjectPath,
        string migratorProjectPath,
        IResourceBuilder<AzurePostgresFlexibleServerResource>? postgres = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        postgres ??= FindSharedPostgres(builder)
            ?? throw new InvalidOperationException(
                $"Add the shared PostgreSQL server with AddCareBridgePostgres() before adding the context '{name}'.");

        return builder.AddCareBridgeContext(name, apiProjectPath, migratorProjectPath, new CareBridgeFlexibleServer(postgres));
    }

    /// <summary>
    /// Adds a bounded context on the PostgreSQL server of the AppHost's target: its database, its migrator and its API, as
    /// <see cref="AddCareBridgeContext(IDistributedApplicationBuilder, string, string, string, IResourceBuilder{AzurePostgresFlexibleServerResource})"/>
    /// describes. On the Kubernetes target (#116) the migrator is a Job that Helm runs before the API is installed or
    /// upgraded, and the API has readiness and liveness probes.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="name">The context name in kebab case, for example <c>care-management</c>.</param>
    /// <param name="apiProjectPath">Path of the context's API project, relative to the AppHost directory.</param>
    /// <param name="migratorProjectPath">Path of the context's migrator project, relative to the AppHost directory.</param>
    /// <param name="postgres">The shared PostgreSQL server.</param>
    /// <returns>The three resources, for further configuration such as messaging references.</returns>
    public static CareBridgeContextResources AddCareBridgeContext(
        this IDistributedApplicationBuilder builder,
        string name,
        string apiProjectPath,
        string migratorProjectPath,
        ICareBridgeDatabaseServer postgres)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiProjectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(migratorProjectPath);
        ArgumentNullException.ThrowIfNull(postgres);

        var database = postgres.AddDatabase($"{name}-db", name.Replace('-', '_'));

        // Launch profiles are not committed (.gitignore), so every setting comes from the AppHost.
        var migrator = builder.AddDotnetProject($"{name}-migrator", migratorProjectPath, ExcludeLaunchProfile)
            .WithReference(database)
            .WaitFor(database)
            .WithPostgresPoolCap(database, CareBridgePostgresConnectionBudget.MigratorMaxPoolSize)
            .PublishAsMigrationJob();

        var api = builder.AddDotnetProject(name, apiProjectPath, ExcludeLaunchProfile)
            .WithHttpEndpoint(name: HttpEndpointName)
            .WithHttpHealthCheck(ReadinessPath)
            .WithReference(database)
            .WaitFor(database)
            .WaitForCompletion(migrator)
            .WithPostgresPoolCap(database, CareBridgePostgresConnectionBudget.ContextApiMaxPoolSize)
            .PublishWithRevisionRollback();

        return new CareBridgeContextResources(database, migrator, api);
    }

    /// <summary>
    /// Publishes a migrator as a manually triggered Azure Container Apps job (#59) instead of a container app. In Azure
    /// nothing waits for a migrator to complete (<c>WaitForCompletion</c> exists in run mode only), so the deployment
    /// starts the job itself and waits for it before the apps get their new revisions
    /// (<c>scripts/azure/cd/run-migration-jobs.sh</c>, docs/deployment/ci-cd.md). One attempt per execution: a failed
    /// migration fails the deployment instead of being retried. On the Kubernetes target (#116) it is a Job that Helm runs
    /// before the apps are installed or upgraded instead
    /// (<see cref="CareBridgeKubernetesHostingExtensions.PublishAsKubernetesJob{T}"/>), with the restricted security
    /// context (<see cref="CareBridgeKubernetesHostingExtensions.WithKubernetesRestrictedSecurity{T}"/>). Does nothing in
    /// run mode.
    /// </summary>
    /// <param name="migrator">The migrator project.</param>
    /// <returns>The migrator.</returns>
    public static IResourceBuilder<DotnetProjectResource> PublishAsMigrationJob(this IResourceBuilder<DotnetProjectResource> migrator)
    {
        ArgumentNullException.ThrowIfNull(migrator);
        if (!migrator.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            return migrator;
        }

        if (migrator.ApplicationBuilder.IsKubernetesTarget())
        {
            return migrator.PublishAsKubernetesJob(MigrationJobTimeoutSeconds).WithKubernetesRestrictedSecurity();
        }

        return migrator.PublishAsAzureContainerAppJob((_, job) =>
        {
            job.Configuration.ReplicaTimeout = MigrationJobTimeoutSeconds;
            job.Configuration.ReplicaRetryLimit = 0;
            // One replica per execution: two migrators must never migrate the same database at once.
            job.Configuration.ManualTriggerConfig = new JobConfigurationManualTriggerConfig { Parallelism = 1, ReplicaCompletionCount = 1 };
        });
    }

    /// <summary>
    /// Publishes an app as a container app in multiple-revision mode (#59): a deployment still sends all traffic to the
    /// newest revision, but the previous revision stays active, so a failed post-deployment smoke test moves the traffic
    /// back to it at once (<c>scripts/azure/cd/rollback.sh</c>) instead of redeploying the old image. The deployment
    /// deactivates older revisions once the new one has passed. On the Kubernetes target (#116) the app is a Deployment, whose
    /// rolling update keeps the previous ReplicaSet for <c>kubectl rollout undo</c>, and it gets readiness and liveness
    /// probes on its <see cref="HttpEndpointName"/> endpoint instead
    /// (<see cref="CareBridgeKubernetesHostingExtensions.WithKubernetesProbes{T}"/>) and the restricted security context
    /// (<see cref="CareBridgeKubernetesHostingExtensions.WithKubernetesRestrictedSecurity{T}"/>). Does nothing in run mode.
    /// </summary>
    /// <param name="app">The app (a context API or the BFF).</param>
    /// <returns>The app.</returns>
    public static IResourceBuilder<DotnetProjectResource> PublishWithRevisionRollback(this IResourceBuilder<DotnetProjectResource> app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            return app;
        }

        if (app.ApplicationBuilder.IsKubernetesTarget())
        {
            return app.WithKubernetesProbes(HttpEndpointName).WithKubernetesRestrictedSecurity();
        }

        return app.PublishAsAzureContainerApp((_, containerApp) =>
            containerApp.Configuration.ActiveRevisionsMode = ContainerAppActiveRevisionsMode.Multiple);
    }

    private static void ExcludeLaunchProfile(ProjectResourceOptions options) => options.ExcludeLaunchProfile = true;

    /// <summary>
    /// Finds the server added by <see cref="AddCareBridgePostgres"/>: the Azure resource itself when publishing, or the
    /// container that stands in for it when running.
    /// </summary>
    private static IResourceBuilder<AzurePostgresFlexibleServerResource>? FindSharedPostgres(IDistributedApplicationBuilder builder)
    {
        var resource = builder.Resources.FirstOrDefault(
            candidate => string.Equals(candidate.Name, PostgresServerName, StringComparison.OrdinalIgnoreCase));

        return resource switch
        {
            AzurePostgresFlexibleServerResource server => builder.CreateResourceBuilder(server),
            PostgresServerResource container when container.TryGetLastAnnotation<SharedServerAnnotation>(out var annotation)
                => builder.CreateResourceBuilder(annotation.Server),
            _ => null,
        };
    }

    /// <summary>Links the local PostgreSQL container to the Azure resource it runs for.</summary>
    private sealed class SharedServerAnnotation(AzurePostgresFlexibleServerResource server) : IResourceAnnotation
    {
        public AzurePostgresFlexibleServerResource Server { get; } = server;
    }
}
