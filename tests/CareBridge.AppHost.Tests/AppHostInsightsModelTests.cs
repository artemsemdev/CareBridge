using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The Insights context in the AppHost model (#86): its database, migrator and API (AddCareBridgeContext), its
/// subscription "insights" on every integration event's topic, its identity (Keycloak in run mode, Entra External ID
/// when published) and its route through the BFF. Builds the model without starting it, so no Docker.
/// </summary>
public sealed class AppHostInsightsModelTests
{
    // Every integration event the other contexts publish: insights projects all of them.
    private static readonly string[] EveryTopic =
    [
        "carebridge.care-management.care-plan-activated.v1",
        "carebridge.care-management.case-opened.v1",
        "carebridge.care-management.case-status-changed.v1",
        "carebridge.care-management.milestone-completed.v1",
        "carebridge.care-management.milestone-missed.v1",
        "carebridge.care-management.milestone-skipped.v1",
        "carebridge.coordination.appointment-booked.v1",
        "carebridge.coordination.appointment-completed.v1",
        "carebridge.coordination.appointment-missed.v1",
        "carebridge.coordination.appointment-status-changed.v1",
        "carebridge.coordination.task-assigned.v1",
        "carebridge.coordination.task-completed.v1",
        "carebridge.coordination.task-created.v1",
        "carebridge.coordination.task-status-changed.v1",
        "carebridge.monitoring.alert-acknowledged.v1",
        "carebridge.monitoring.alert-escalated.v1",
        "carebridge.monitoring.alert-raised.v1",
        "carebridge.monitoring.alert-resolved.v1",
        "carebridge.monitoring.observation-recorded.v1",
        "carebridge.notifications.notification-sent.v1",
    ];

    [Fact]
    public async Task Insights_HasItsDatabase_AndTheApiStartsAfterItsMigratorHasFinished()
    {
        var appHost = await CreateRunModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "insights");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "insights-migrator");
        Assert.Single(appHost.Resources, resource => resource.Name == "insights-db");

        Assert.Contains(api.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == migrator && wait.WaitType == WaitType.WaitForCompletion);
        Assert.Contains("ConnectionStrings__insights-db", (await GetEnvironmentAsync(api)).Keys);
        Assert.Contains("ConnectionStrings__insights-db", (await GetEnvironmentAsync(migrator)).Keys);
    }

    [Fact]
    public async Task Insights_Api_UsesTheServiceBus_AndTrustsTheRealmForItsOwnAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "insights"));

        Assert.Contains("ConnectionStrings__messaging", environment.Keys);
        Assert.Contains("keycloak", environment["CareBridge__Security__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-insights", environment["CareBridge__Security__Audience"]);
        Assert.Equal("carebridge-bff", environment["CareBridge__Security__AuthorizedParty"]);
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name == "insights-api-client-id");

        // Architecture rule 10: insights reads events only. It has no connection to another context's database and no
        // service reference to another context's API.
        Assert.All(
            environment.Keys.Where(key => key.StartsWith("ConnectionStrings__", StringComparison.Ordinal)),
            key => Assert.Matches("^ConnectionStrings__(insights[-_]db|messaging)$", key));
        Assert.DoesNotContain(environment.Keys, key => key.StartsWith("services__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Messaging_InsightsSubscribesToEveryIntegrationEvent()
    {
        var appHost = await CreateRunModelAsync();

        var insightsTopics = appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
            .Where(subscription => subscription.SubscriptionName == "insights")
            .Select(subscription => subscription.Parent.TopicName)
            .Order(StringComparer.Ordinal);
        // Every topic but the access events the BFF publishes for the audit log only (#85).
        var allTopics = appHost.Resources.OfType<AzureServiceBusTopicResource>()
            .Select(topic => topic.TopicName)
            .Where(topic => !topic.StartsWith("carebridge.audit.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

        Assert.Equal(EveryTopic, insightsTopics);
        Assert.Equal(EveryTopic, allTopics);
    }

    [Fact]
    public async Task Bff_RoutesInsights_WithATokenForItsAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff"));

        Assert.Equal("carebridge-insights", environment["Bff__Contexts__insights__Audience"]);
        Assert.Contains(environment.Keys, key => key.StartsWith("services__insights__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishModel_Insights_TrustsEntraExternalId_ForItsOwnClientId_AndItsMigratorIsAContainerAppsJob()
    {
        await using var appHost = await CreatePublishModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "insights");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "insights-migrator");
        var environment = await GetEnvironmentAsync(api);

        Assert.Equal("{bff-oidc-authority.value}", environment["CareBridge__Security__Authority"]);
        Assert.Equal("{insights-api-client-id.value}", environment["CareBridge__Security__Audience"]);
        Assert.Equal("{bff-oidc-client-id.value}", environment["CareBridge__Security__AuthorizedParty"]);
        Assert.DoesNotContain(environment, variable => variable.Value.Contains("keycloak", StringComparison.Ordinal));
        Assert.True(migrator.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
        Assert.False(api.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());

        var clientId = Assert.IsType<ParameterResource>(
            Assert.Single(appHost.Resources, resource => resource.Name == "insights-api-client-id"));
        Assert.False(clientId.Secret);
        Assert.Null(clientId.Default);
    }

    [Fact]
    public void Bicep_Insights_ContainerApp_HasTheEntraSettings_AndEveryTopicHasItsSubscription()
    {
        // infra/azure is what the AppHost generates (scripts/ci/verify-azure-infra.sh).
        var api = File.ReadAllText(Path.Combine(RepositoryRoot(), "infra", "azure", "insights", "insights.bicep"));
        var messaging = File.ReadAllText(Path.Combine(RepositoryRoot(), "infra", "azure", "messaging", "messaging.bicep"));

        Assert.Contains("param insights_api_client_id_value string", api, StringComparison.Ordinal);
        Assert.Matches(Setting("Audience", "insights_api_client_id_value"), api);
        Assert.DoesNotContain("@secure()", api, StringComparison.Ordinal);
        Assert.Equal(EveryTopic.Length, Regex.Count(messaging, @"name: 'insights'\s", RegexOptions.None, TimeSpan.FromSeconds(1)));

        static Regex Setting(string name, string value) =>
            new($@"name: 'CareBridge__Security__{name}'\s+value: {value}\s", RegexOptions.None, TimeSpan.FromSeconds(1));
    }

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()],
            TestContext.Current.CancellationToken);

    private static Task<IDistributedApplicationTestingBuilder> CreateRunModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeLegacy=false", "--AppHost:IncludeWeb=false"],
            TestContext.Current.CancellationToken);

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

    // The publish operation renders references as expressions instead of resolving them, so nothing is started.
    private static async Task<Dictionary<string, string>> GetEnvironmentAsync(IResource resource)
    {
        var configuration = await ExecutionConfigurationBuilder.Create(resource)
            .WithEnvironmentVariablesConfig()
            .BuildAsync(
                new DistributedApplicationExecutionContext(DistributedApplicationOperation.Publish),
                NullLogger.Instance,
                TestContext.Current.CancellationToken);

        Assert.Null(configuration.Exception);
        return configuration.EnvironmentVariables.ToDictionary(variable => variable.Key, variable => variable.Value, StringComparer.Ordinal);
    }
}
