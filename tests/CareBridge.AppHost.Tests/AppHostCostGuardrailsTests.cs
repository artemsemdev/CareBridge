using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Azure.Provisioning.AppContainers;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The cost guardrails of the published environment (#97, ADR-017), checked without Azure: the context APIs scale to
/// zero on HTTP requests (with the optional demo-hours cron rule), the BFF keeps one replica, the PostgreSQL stop schedule
/// is deployed disabled unless asked for, and the budget alerts through the action group instead of an address. The
/// Bicep half reads the committed infra/azure, which scripts/ci/verify-azure-infra.sh keeps equal to what the AppHost
/// generates.
/// </summary>
public sealed class AppHostCostGuardrailsTests
{
    private static readonly string[] ContextApis = ["care-management", "monitoring", "coordination", "notifications", "audit", "insights"];

    [Fact]
    public void Bicep_ContextApis_ScaleToZero_OnHttpRequests_WithoutTheDemoHoursRuleByDefault()
    {
        foreach (var context in ContextApis)
        {
            var app = ReadBicep(context, $"{context}.bicep");
            Assert.Matches(ScaleToZeroOnHttp(), app);
            Assert.DoesNotContain("'cron'", app, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Bicep_Bff_KeepsOneReplica_WithoutScaleRules()
    {
        var bff = ReadBicep("bff", "bff.bicep");
        Assert.Matches(new Regex(@"scale: \{\s+minReplicas: 1\s+maxReplicas: 1\s+\}", RegexOptions.None, TimeSpan.FromSeconds(1)), bff);
    }

    [Fact]
    public async Task PublishModel_ByDefault_TheContextApisHaveOnlyTheHttpRule()
    {
        await using var appHost = await CreatePublishModelAsync([]);

        foreach (var context in ContextApis)
        {
            var scale = ApplyCustomizations(appHost, context).Template.Scale;
            Assert.Equal(0, scale.MinReplicas.Value);
            Assert.Equal(2, scale.MaxReplicas.Value);
            var rule = Assert.Single(Rules(scale));
            Assert.Equal("http", rule.Name.Value);
            Assert.Equal("10", rule.Http.Metadata["concurrentRequests"].Value);
        }
    }

    [Fact]
    public async Task PublishModel_WarmContextsDuringDemoHours_KeepsOneReplicaOfEveryContextApiInDemoHours_AndLeavesTheBffAlone()
    {
        await using var appHost = await CreatePublishModelAsync(
            ["--AzureLandingZone:WarmContextsDuringDemoHours=true", "--AzureLandingZone:DemoHoursStartUtc=7", "--AzureLandingZone:DemoHoursEndUtc=19"]);

        foreach (var context in ContextApis)
        {
            var scale = ApplyCustomizations(appHost, context).Template.Scale;
            Assert.Equal(0, scale.MinReplicas.Value);
            Assert.Equal(["http", "demo-hours"], Rules(scale).Select(rule => rule.Name.Value));

            var cron = Rules(scale).Single(rule => rule.Name.Value == "demo-hours").Custom;
            Assert.Equal("cron", cron.CustomScaleRuleType.Value);
            Assert.Equal("Etc/UTC", cron.Metadata["timezone"].Value);
            Assert.Equal("0 7 * * 1-5", cron.Metadata["start"].Value);
            Assert.Equal("0 19 * * 1-5", cron.Metadata["end"].Value);
            Assert.Equal("1", cron.Metadata["desiredReplicas"].Value);
        }

        var bff = ApplyCustomizations(appHost, "bff").Template.Scale;
        Assert.DoesNotContain(Rules(bff), rule => rule.Name.Value == "demo-hours");
        Assert.Equal(1, bff.MaxReplicas.Value);
    }

    [Fact]
    public void Bicep_PostgresSchedule_IsDisabledByDefault_AndStopsAndStartsTheServerWithItsOwnIdentity()
    {
        var main = ReadBicep(".", "main.bicep");
        Assert.Contains("param postgres_auto_stop string = 'false'", main, StringComparison.Ordinal);
        Assert.Contains("autoStop: postgres_auto_stop", main, StringComparison.Ordinal);
        Assert.Contains("postgresServerName: postgres.outputs.name", main, StringComparison.Ordinal);

        var schedule = ReadBicep("postgres-schedule", "postgres-schedule.bicep");
        Assert.Contains("param autoStop string = 'false'", schedule, StringComparison.Ordinal);
        Assert.Contains("state: enabled ? 'Enabled' : 'Disabled'", schedule, StringComparison.Ordinal);
        Assert.Contains("'Microsoft.Logic/workflows@", schedule, StringComparison.Ordinal);
        Assert.Contains("type: 'Recurrence'", schedule, StringComparison.Ordinal);
        Assert.Contains("timeZone: 'UTC'", schedule, StringComparison.Ordinal);
        Assert.Contains("name: 'stop'", schedule, StringComparison.Ordinal);
        Assert.Contains("name: 'start'", schedule, StringComparison.Ordinal);
        Assert.Contains("uri: '${serverUrl}/${schedule.name}?api-version=", schedule, StringComparison.Ordinal);

        // Each Logic App signs in with its own identity, which has Contributor on the server and nowhere else.
        Assert.Contains("type: 'ManagedServiceIdentity'", schedule, StringComparison.Ordinal);
        Assert.Contains("type: 'SystemAssigned'", schedule, StringComparison.Ordinal);
        Assert.Contains("scope: server", schedule, StringComparison.Ordinal);
        Assert.Contains("b24988ac-6180-42a0-ab88-20f3382dd24c", schedule, StringComparison.Ordinal);
        Assert.DoesNotContain("scope: resourceGroup()", schedule, StringComparison.Ordinal);
    }

    [Fact]
    public void Bicep_Budget_NotifiesTheActionGroupAndTheOwners_AndNeedsNoAddress()
    {
        var main = ReadBicep(".", "main.bicep");
        Assert.DoesNotContain("budget_alert_email", main, StringComparison.Ordinal);
        Assert.Matches(
            new Regex(@"module budget 'budget/budget\.bicep' = \{(?:[^}]|\}(?!\n\}))*?actionGroupId: alert_routing\.outputs\.id", RegexOptions.None, TimeSpan.FromSeconds(1)),
            main);

        var budget = ReadBicep("budget", "budget.bicep");
        Assert.Contains("contactGroups: contactGroups", budget, StringComparison.Ordinal);
        Assert.Contains("'Owner'", budget, StringComparison.Ordinal);
        Assert.Contains("contactEmails: []", budget, StringComparison.Ordinal);
        foreach (var threshold in new[] { "threshold: 50", "threshold: 80", "threshold: 100" })
        {
            Assert.Contains(threshold, budget, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("teardown.yml")]
    [InlineData("spin-up.yml")]
    public void Workflows_TeardownAndSpinUp_AreManualOnly_WithOidcAndPinnedActions(string workflow)
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", workflow));

        Assert.Matches(new Regex(@"^on:\n  workflow_dispatch:\n", RegexOptions.Multiline, TimeSpan.FromSeconds(1)), text);
        Assert.DoesNotMatch(new Regex(@"^  (schedule|push|pull_request\w*):", RegexOptions.Multiline, TimeSpan.FromSeconds(1)), text);
        Assert.Contains("permissions: {}", text, StringComparison.Ordinal);
        Assert.Contains("id-token: write", text, StringComparison.Ordinal);
        Assert.Contains("uses: azure/login@", text, StringComparison.Ordinal);
        Assert.Contains("name: ${{ inputs.environment }}", text, StringComparison.Ordinal);

        // Every external action is pinned to a full commit SHA.
        foreach (Match uses in new Regex(@"uses: (?<action>[^.\s][^@\s]*)@(?<ref>\S+)", RegexOptions.None, TimeSpan.FromSeconds(1)).Matches(text))
        {
            Assert.Matches(new Regex("^[0-9a-f]{40}$", RegexOptions.None, TimeSpan.FromSeconds(1)), uses.Groups["ref"].Value);
        }
    }

    [Fact]
    public void Workflows_Teardown_ChecksTheConfirmationBeforeSigningIn_AndPassesItToTheScript()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), ".github", "workflows", "teardown.yml"));

        var check = text.IndexOf("if [ \"$CONFIRM\" != \"$RESOURCE_GROUP\" ]; then", StringComparison.Ordinal);
        var signIn = text.IndexOf("uses: azure/login@", StringComparison.Ordinal);
        Assert.InRange(check, 0, signIn);
        Assert.Contains("scripts/azure/teardown.sh \"${arguments[@]}\"", text, StringComparison.Ordinal);
        Assert.Contains("arguments=(\"$ENVIRONMENT\" --confirm \"$CONFIRM\")", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Runs every <c>PublishAsAzureContainerApp</c> customization of an app on an empty container app, as Aspire does
    /// when it generates the app's module.
    /// </summary>
    private static ContainerApp ApplyCustomizations(IDistributedApplicationTestingBuilder appHost, string name)
    {
        var resource = Assert.Single(appHost.Resources, candidate => candidate.Name == name);
        var app = new ContainerApp("app")
        {
            Configuration = new ContainerAppConfiguration(),
            Template = new ContainerAppTemplate { Scale = new ContainerAppScale { MinReplicas = 1 } },
        };
        foreach (var customization in resource.Annotations.OfType<AzureContainerAppCustomizationAnnotation>())
        {
            customization.Configure(null!, app);
        }

        return app;
    }

    private static ContainerAppScaleRule[] Rules(ContainerAppScale scale) =>
        scale.Rules.Select(rule => Assert.IsType<ContainerAppScaleRule>(rule.Value)).ToArray();

    // minReplicas: 0, maxReplicas: 2 (the PostgreSQL connection budget, #272), then the HTTP rule (10 concurrent requests
    // per replica) as the first rule.
    private static Regex ScaleToZeroOnHttp() => new(
        @"scale: \{\s+minReplicas: 0\s+maxReplicas: 2\s+rules: \[\s+\{\s+name: 'http'\s+http: \{\s+metadata: \{\s+concurrentRequests: '10'",
        RegexOptions.None,
        TimeSpan.FromSeconds(1));

    private static string ReadBicep(string module, string file) => File.ReadAllText(Path.Combine(RepositoryRoot(), "infra", "azure", module, file));

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory.FullName;
    }

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync(string[] settings) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath(), .. settings],
            TestContext.Current.CancellationToken);
}
