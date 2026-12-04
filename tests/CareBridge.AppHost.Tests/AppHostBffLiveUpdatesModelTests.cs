using System.Text.RegularExpressions;
using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The BFF's live updates in the AppHost model (#81, ADR-020): its subscription "bff" on exactly the topics its live hub
/// pushes, its Service Bus connection, and in Azure the Data Receiver role (with Data Sender for the access events it
/// publishes, #85, and never Data Owner) and one replica. Builds the model without starting it, so no Docker; the Azure
/// half reads the committed Bicep, which scripts/ci/verify-azure-infra.sh keeps equal to what the AppHost generates.
/// </summary>
public sealed class AppHostBffLiveUpdatesModelTests
{
    /// <summary>The topics the BFF pushes: CareBridge.Bff's LiveEventTopics.All.</summary>
    private static readonly string[] LiveTopics =
    [
        "carebridge.coordination.task-assigned.v1",
        "carebridge.coordination.task-created.v1",
        "carebridge.coordination.task-status-changed.v1",
        "carebridge.monitoring.alert-acknowledged.v1",
        "carebridge.monitoring.alert-escalated.v1",
        "carebridge.monitoring.alert-raised.v1",
        "carebridge.monitoring.alert-resolved.v1",
        "carebridge.notifications.notification-sent.v1",
    ];

    [Fact]
    public async Task Messaging_TheBffSubscribesToTheAlertTaskAndNotificationTopics_AndNoOther()
    {
        var appHost = await CreateRunModelAsync();

        var bffTopics = appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
            .Where(subscription => subscription.SubscriptionName == "bff")
            .Select(subscription => subscription.Parent.TopicName)
            .Order(StringComparer.Ordinal);

        Assert.Equal(LiveTopics, bffTopics);
    }

    [Fact]
    public async Task Bff_UsesTheServiceBus_AndStartsOnceItIsReady()
    {
        var appHost = await CreateRunModelAsync();

        var bff = Assert.Single(appHost.Resources, resource => resource.Name == "bff");
        var environment = await GetEnvironmentAsync(bff);

        Assert.Contains("ConnectionStrings__messaging", environment.Keys);
        Assert.Contains(bff.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource.Name == "messaging");
    }

    [Fact]
    public async Task PublishModel_Bff_ReadsTheNamespaceWithItsManagedIdentity()
    {
        await using var appHost = await CreatePublishModelAsync();

        var bff = Assert.Single(appHost.Resources, resource => resource.Name == "bff");
        var environment = await GetEnvironmentAsync(bff);

        // The namespace (its endpoint in the Bicep, Bicep_Bff_GetsServiceBusDataReceiverOnly_AndRunsOneReplica), never a key.
        Assert.Equal("{messaging.connectionString}", environment["ConnectionStrings__messaging"]);
        Assert.DoesNotContain(environment, variable => variable.Value.Contains("SharedAccessKey", StringComparison.OrdinalIgnoreCase));

        // The managed identity's roles on the namespace: Data Receiver for the live updates, Data Sender for the access
        // events (#85), and no other Service Bus role.
        var roles = bff.Annotations.OfType<RoleAssignmentAnnotation>()
            .Where(annotation => annotation.Target.Name == "messaging")
            .SelectMany(annotation => annotation.Roles)
            .Select(role => role.Name)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(["AzureServiceBusDataReceiver", "AzureServiceBusDataSender"], roles);
    }

    [Fact]
    public void Bicep_Bff_GetsServiceBusDataReceiverAndSenderOnly_AndRunsOneReplica()
    {
        var roles = ReadBicep("bff-roles-messaging", "bff-roles-messaging.bicep");
        var main = ReadBicep(".", "main.bicep");
        var bff = ReadBicep("bff", "bff.bicep");

        // Azure Service Bus Data Receiver and Data Sender (the access events, #85); never Data Owner (090c5cfd-...).
        Assert.Contains("4f6d3b9b-027b-4f4c-9142-0e5a2a2247e0", roles, StringComparison.Ordinal);
        Assert.Contains("69a216fc-b8fb-44d8-bc22-1f3c2cd27a39", roles, StringComparison.Ordinal);
        Assert.DoesNotContain("090c5cfd-751d-490a-894a-3ce6f1109419", roles, StringComparison.Ordinal);
        Assert.Contains("scope: messaging", roles, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"module bff_roles_messaging [^\n]+\n(?:[^\n]*\n){0,8}?\s+principalId: bff_identity\.outputs\.principalId", RegexOptions.None, TimeSpan.FromSeconds(1)), main);

        // Self-hosted SignalR: one replica, so every connection and every event meet in the same process (ADR-020).
        Assert.Matches(new Regex(@"scale: \{\s+minReplicas: 1\s+maxReplicas: 1\s+\}", RegexOptions.None, TimeSpan.FromSeconds(1)), bff);
        Assert.Matches(new Regex(@"name: 'ConnectionStrings__messaging'\s+value: messaging_outputs_servicebusendpoint\s", RegexOptions.None, TimeSpan.FromSeconds(1)), bff);
    }

    [Theory]
    [InlineData("monitoring")]
    [InlineData("coordination")]
    [InlineData("notifications")]
    public void Bicep_EveryLiveTopic_HasTheBffSubscription(string context)
    {
        var messaging = ReadBicep("messaging", "messaging.bicep");

        foreach (var topic in LiveTopics.Where(topic => topic.StartsWith($"carebridge.{context}.", StringComparison.Ordinal)))
        {
            var resource = topic["carebridge.".Length..].Replace('.', '_').Replace('-', '_');
            Assert.Contains($"resource {resource}_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@", messaging, StringComparison.Ordinal);
        }
    }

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
            ["--AppHost:IncludeLegacy=false", "--AppHost:IncludeWeb=false"],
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
