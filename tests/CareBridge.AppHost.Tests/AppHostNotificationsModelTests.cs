using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The Notifications context in the AppHost model (#80): its database, migrator and API (AddCareBridgeContext), its
/// messaging (subscriptions on monitoring's alert-raised and alert-escalated and coordination's appointment-missed, its
/// topic notification-sent) and identity, its route through the BFF, and its e-mail channel: Mailpit in run mode, Azure
/// Communication Services with the API's managed identity when published. Builds the model without starting it, so no
/// Docker.
/// </summary>
public sealed partial class AppHostNotificationsModelTests
{
    [Fact]
    public async Task Notifications_HasItsDatabase_AndTheApiStartsAfterItsMigratorHasFinished()
    {
        var appHost = await CreateRunModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "notifications");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "notifications-migrator");
        Assert.Single(appHost.Resources, resource => resource.Name == "notifications-db");

        Assert.Contains(api.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == migrator && wait.WaitType == WaitType.WaitForCompletion);
        Assert.Contains("ConnectionStrings__notifications-db", (await GetEnvironmentAsync(api)).Keys);
        Assert.Contains("ConnectionStrings__notifications-db", (await GetEnvironmentAsync(migrator)).Keys);
    }

    [Fact]
    public async Task Notifications_Api_UsesTheServiceBus_AndTrustsTheRealmForItsOwnAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "notifications"));

        Assert.Contains("ConnectionStrings__messaging", environment.Keys);
        Assert.Contains("keycloak", environment["CareBridge__Security__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-notifications", environment["CareBridge__Security__Audience"]);
        Assert.Equal("carebridge-bff", environment["CareBridge__Security__AuthorizedParty"]);
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name == "notifications-api-client-id");
    }

    [Fact]
    public async Task Notifications_Api_SendsEmailToMailpit_WithLinksToTheBff()
    {
        var appHost = await CreateRunModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "notifications");
        var mailpit = Assert.Single(appHost.Resources, resource => resource.Name == "mailpit");
        var environment = await GetEnvironmentAsync(api);

        Assert.Equal("Smtp", environment["Notifications__Email__Provider"]);
        Assert.Equal("{mailpit.connectionString}", environment["ConnectionStrings__mailpit"]);
        Assert.Contains(api.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == mailpit);
        // The SPA is served by the BFF (AppHost:BffUrl), so a link in a notification opens it there.
        Assert.Equal("https://localhost:7100", environment["Notifications__Links__SpaBaseUrl"]);
        // Run mode never touches Azure: no identity or Communication Services module.
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name is "notifications-identity" or "notifications-email");
    }

    [Theory]
    [InlineData("carebridge.monitoring.alert-raised.v1")]
    [InlineData("carebridge.monitoring.alert-escalated.v1")]
    [InlineData("carebridge.coordination.appointment-missed.v1")]
    public async Task Messaging_NotificationsSubscribesToTheEventsItNotifiesAbout(string topicName)
    {
        var appHost = await CreateRunModelAsync();

        var notificationsTopics = appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
            .Where(subscription => subscription.SubscriptionName == "notifications")
            .Select(subscription => subscription.Parent.TopicName)
            .ToList();

        Assert.Contains(topicName, notificationsTopics);
        Assert.Equal(3, notificationsTopics.Count);
    }

    [Fact]
    public async Task Messaging_HasTheNotificationSentTopic_WithTheAuditBffAndInsightsSubscriptions()
    {
        var appHost = await CreateRunModelAsync();

        var topic = Assert.Single(
            appHost.Resources.OfType<AzureServiceBusTopicResource>(),
            resource => resource.TopicName == "carebridge.notifications.notification-sent.v1");

        Assert.Equal(
            ["audit", "bff", "insights"],
            appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
                .Where(subscription => subscription.Parent == topic)
                .Select(subscription => subscription.SubscriptionName));
    }

    [Fact]
    public async Task Bff_RoutesNotifications_WithATokenForItsAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff"));

        Assert.Equal("carebridge-notifications", environment["Bff__Contexts__notifications__Audience"]);
        Assert.Contains(environment.Keys, key => key.StartsWith("services__notifications__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishModel_Notifications_SendsWithAzureCommunicationServices_AndHasNoMailpit()
    {
        await using var appHost = await CreatePublishModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "notifications");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "notifications-migrator");
        var environment = await GetEnvironmentAsync(api);

        Assert.Equal("AzureCommunicationServices", environment["Notifications__Email__Provider"]);
        Assert.Equal("{notifications-email.outputs.endpoint}", environment["Notifications__Email__AzureCommunicationServices__Endpoint"]);
        Assert.Equal("{notifications-email.outputs.senderAddress}", environment["Notifications__Email__SenderAddress"]);
        Assert.Contains("bff", environment["Notifications__Links__SpaBaseUrl"], StringComparison.Ordinal);
        Assert.DoesNotContain("ConnectionStrings__mailpit", environment.Keys);
        Assert.DoesNotContain(environment, variable => variable.Value.Contains("mailpit", StringComparison.Ordinal));
        Assert.Equal("{notifications-api-client-id.value}", environment["CareBridge__Security__Audience"]);

        // The API signs in with the identity the e-mail module grants its role to.
        Assert.True(api.TryGetLastAnnotation<AppIdentityAnnotation>(out var identity));
        Assert.Equal("notifications-identity", Assert.IsType<AzureUserAssignedIdentityResource>(identity.IdentityResource).Name);
        Assert.True(migrator.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());

        var clientId = Assert.IsType<ParameterResource>(
            Assert.Single(appHost.Resources, resource => resource.Name == "notifications-api-client-id"));
        Assert.False(clientId.Secret);
        Assert.Null(clientId.Default);
    }

    [Fact]
    public void Bicep_NotificationsEmail_GrantsTheApiIdentityTheEmailRole_OnItsOwnResource_WithoutAKey()
    {
        // infra/azure is what the AppHost generates (scripts/ci/verify-azure-infra.sh).
        var email = ReadBicep("notifications-email", "notifications-email.bicep");
        var main = ReadBicep(".", "main.bicep");
        var api = ReadBicep("notifications", "notifications.bicep");

        Assert.Contains("'Microsoft.Communication/communicationServices@", email, StringComparison.Ordinal);
        Assert.Contains("domainManagement: 'AzureManaged'", email, StringComparison.Ordinal);
        Assert.Contains("userEngagementTracking: 'Disabled'", email, StringComparison.Ordinal);
        // Communication and Email Service Owner, scoped to the Communication Services resource.
        Assert.Contains("09976791-48a7-449e-bb21-39d1a415f350", email, StringComparison.Ordinal);
        Assert.Contains("scope: communication", email, StringComparison.Ordinal);
        Assert.DoesNotContain("listKeys", email, StringComparison.Ordinal);
        Assert.DoesNotContain("connectionString", email, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("principalId: notifications_identity.outputs.principalId", main, StringComparison.Ordinal);
        Assert.Matches(Setting("Notifications__Email__Provider", "'AzureCommunicationServices'"), api);
        Assert.Matches(Setting("Notifications__Email__AzureCommunicationServices__Endpoint", "notifications_email_outputs_endpoint"), api);
        Assert.Matches(Setting("AZURE_CLIENT_ID", "notifications_identity_outputs_clientid"), api);
        Assert.DoesNotContain("@secure()", api, StringComparison.Ordinal);
    }

    private static Regex Setting(string name, string value) =>
        new($@"name: '{name}'\s+value: {value}\s", RegexOptions.None, TimeSpan.FromSeconds(1));

    private static string ReadBicep(string module, string file)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, "infra", "azure", module, file));
    }

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()],
            TestContext.Current.CancellationToken);

    private static Task<IDistributedApplicationTestingBuilder> CreateRunModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeWeb=false"],
            TestContext.Current.CancellationToken);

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
