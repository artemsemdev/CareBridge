using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The Audit context in the AppHost model (#84): its database, migrator and API (AddCareBridgeContext), its messaging
/// (the <c>audit</c> subscription of every topic) and identity, its route through the BFF, and the append-only runtime
/// login: in run mode the migrator creates it with a generated password and the API connects as it, not as the owner.
/// Builds the model without starting it, so no Docker.
/// </summary>
public sealed class AppHostAuditModelTests
{
    [Fact]
    public async Task Audit_HasItsDatabase_AndTheApiStartsAfterItsMigratorHasFinished()
    {
        var appHost = await CreateRunModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "audit");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "audit-migrator");
        Assert.Single(appHost.Resources, resource => resource.Name == "audit-db");

        Assert.Contains(api.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == migrator && wait.WaitType == WaitType.WaitForCompletion);
        Assert.Equal("{audit-db.connectionString};Maximum Pool Size=5", (await GetEnvironmentAsync(migrator))["ConnectionStrings__audit-db"]);
    }

    [Fact]
    public async Task Audit_Api_ConnectsAsTheAppendOnlyLogin_ThatTheMigratorCreates_WithAGeneratedPassword()
    {
        var appHost = await CreateRunModelAsync();

        var api = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "audit"));
        var migrator = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "audit-migrator"));

        // The API's connection string names the runtime login, not the server's superuser that owns the database.
        var connectionString = api["ConnectionStrings__audit-db"];
        Assert.Contains("Username=carebridge_audit_api;", connectionString, StringComparison.Ordinal);
        Assert.Contains("Password={audit-db-runtime-password.value};", connectionString, StringComparison.Ordinal);
        // The pool cap (#272) applies to the runtime login's connection string too.
        Assert.EndsWith("Database=audit;Maximum Pool Size=7", connectionString, StringComparison.Ordinal);
        Assert.DoesNotContain("postgres-password", connectionString, StringComparison.Ordinal);

        Assert.Equal("carebridge_audit_api", migrator["Audit__Database__RuntimeLogin"]);
        Assert.Equal("{audit-db-runtime-password.value}", migrator["Audit__Database__RuntimePassword"]);

        // Generated on first run and kept in the AppHost's user secrets: never a value in a tracked file.
        var password = Assert.IsType<ParameterResource>(Assert.Single(appHost.Resources, resource => resource.Name == "audit-db-runtime-password"));
        Assert.True(password.Secret);
        Assert.NotNull(password.Default);
        Assert.Equal("UserSecretsParameterDefault", password.Default.GetType().Name);
    }

    [Fact]
    public async Task Audit_Api_UsesTheServiceBus_AndTrustsTheRealmForItsOwnAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "audit"));

        Assert.Contains("ConnectionStrings__messaging", environment.Keys);
        Assert.Contains("keycloak", environment["CareBridge__Security__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-audit", environment["CareBridge__Security__Audience"]);
        Assert.Equal("carebridge-bff", environment["CareBridge__Security__AuthorizedParty"]);
    }

    [Fact]
    public async Task Messaging_EveryTopic_HasTheAuditSubscription()
    {
        var appHost = await CreateRunModelAsync();

        var topics = appHost.Resources.OfType<AzureServiceBusTopicResource>().ToList();
        var audited = appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
            .Where(subscription => subscription.SubscriptionName == "audit")
            .Select(subscription => subscription.Parent)
            .ToList();

        // The contexts' 20 events and the BFF's access events (#85).
        Assert.Equal(21, topics.Count);
        Assert.All(topics, topic => Assert.Contains(topic, audited));
    }

    [Fact]
    public async Task Messaging_TheAccessEventTopic_HasOnlyTheAuditSubscription()
    {
        var appHost = await CreateRunModelAsync();

        var topic = Assert.Single(
            appHost.Resources.OfType<AzureServiceBusTopicResource>(),
            resource => resource.TopicName == "carebridge.audit.patient-record-accessed.v1");
        var subscriptions = appHost.Resources.OfType<AzureServiceBusSubscriptionResource>()
            .Where(subscription => subscription.Parent == topic)
            .Select(subscription => subscription.SubscriptionName);

        Assert.Equal(["audit"], subscriptions);
    }

    [Fact]
    public void Bicep_TheAccessEventTopic_HasTheAuditSubscription()
    {
        // infra/azure is what the AppHost generates (scripts/ci/verify-azure-infra.sh).
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var messaging = File.ReadAllText(Path.Combine(directory.FullName, "infra", "azure", "messaging", "messaging.bicep"));

        Assert.Contains("name: 'carebridge.audit.patient-record-accessed.v1'", messaging, StringComparison.Ordinal);
        Assert.Contains(
            "resource audit_patient_record_accessed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@",
            messaging,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bff_RoutesAudit_WithATokenForItsAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff"));

        Assert.Equal("carebridge-audit", environment["Bff__Contexts__audit__Audience"]);
        Assert.Contains(environment.Keys, key => key.StartsWith("services__audit__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishModel_Audit_UsesItsEntraAudience_AndNoGeneratedPassword()
    {
        await using var appHost = await CreatePublishModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "audit");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "audit-migrator");
        var environment = await GetEnvironmentAsync(api);

        Assert.Equal("{audit-api-client-id.value}", environment["CareBridge__Security__Audience"]);
        Assert.Equal("{audit-db.connectionString};Maximum Pool Size=7", environment["ConnectionStrings__audit-db"]);
        Assert.DoesNotContain("Audit__Database__RuntimePassword", (await GetEnvironmentAsync(migrator)).Keys);
        Assert.DoesNotContain(appHost.Resources, resource => resource.Name == "audit-db-runtime-password");
        Assert.True(migrator.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());

        var clientId = Assert.IsType<ParameterResource>(Assert.Single(appHost.Resources, resource => resource.Name == "audit-api-client-id"));
        Assert.False(clientId.Secret);
        Assert.Null(clientId.Default);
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
