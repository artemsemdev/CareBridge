using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The synthetic data generator and demo reset in the AppHost model (#99): manual only (a dashboard command locally, a
/// manually triggered Container Apps job in Azure), its own client credentials identity, which care management,
/// monitoring and coordination trust, and every database it empties. Builds the model without starting it, so no Docker.
/// </summary>
public sealed class AppHostDemoResetModelTests
{
    private static readonly string[] Apis = ["care-management", "monitoring", "coordination"];

    private static readonly string[] Databases =
        ["care-management-db", "monitoring-db", "coordination-db", "notifications-db", "audit-db", "insights-db", "bff-db"];

    [Fact]
    public async Task DemoReset_ByDefault_WaitsForItsCommand_ThatAsksForConfirmation()
    {
        var appHost = await CreateRunModelAsync();

        var reset = Assert.Single(appHost.Resources, resource => resource.Name == "demo-reset");

        Assert.True(reset.HasAnnotationOfType<ExplicitStartupAnnotation>(), "the reset is manual: WithExplicitStart");
        var command = Assert.Single(reset.Annotations.OfType<ResourceCommandAnnotation>(), command => command.Name == "reset-demo-data");
        Assert.Equal("Reset demo data", command.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(command.ConfirmationMessage), "a reset replaces every context's data: it asks first");
    }

    [Fact]
    public async Task DemoReset_WithGenerateDemoData_StartsWithTheAppHost()
    {
        var appHost = await CreateRunModelAsync("--AppHost:GenerateDemoData=true");

        var reset = Assert.Single(appHost.Resources, resource => resource.Name == "demo-reset");

        Assert.False(reset.HasAnnotationOfType<ExplicitStartupAnnotation>());
    }

    [Fact]
    public async Task DemoReset_CallsTheThreeApisDirectly_AndReferencesEveryDatabaseItEmpties()
    {
        var appHost = await CreateRunModelAsync();

        var reset = Assert.Single(appHost.Resources, resource => resource.Name == "demo-reset");
        var environment = await GetEnvironmentAsync(reset);

        foreach (var api in Apis)
        {
            Assert.Contains(environment.Keys, key => key.StartsWith($"services__{api}__", StringComparison.Ordinal));
            Assert.Contains(reset.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource.Name == api);
        }

        Assert.DoesNotContain(environment.Keys, key => key.StartsWith("services__bff__", StringComparison.Ordinal));
        foreach (var database in Databases)
        {
            Assert.EndsWith(";Maximum Pool Size=1", environment[$"ConnectionStrings__{database}"], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DemoReset_GetsItsClientCredentials_WithTheSecretAsAGeneratedSecretParameter()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "demo-reset"));

        Assert.EndsWith("/realms/carebridge", environment["CareBridge__ClientCredentials__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-synthetic-data", environment["CareBridge__ClientCredentials__ClientId"]);
        Assert.Equal("{keycloak-synthetic-data-secret.value}", environment["CareBridge__ClientCredentials__ClientSecret"]);
        Assert.Equal("synthetic-persona-cora", environment["SyntheticData__CoordinatorSubject"]);

        var secret = Assert.IsType<ParameterResource>(Assert.Single(appHost.Resources, resource => resource.Name == "keycloak-synthetic-data-secret"));
        Assert.True(secret.Secret);
        // Generated on first run and kept in the AppHost's user secrets, never in a tracked file.
        Assert.NotNull(secret.Default);

        var keycloak = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "keycloak"));
        Assert.Equal("{keycloak-synthetic-data-secret.value}", keycloak["CAREBRIDGE_SYNTHETIC_DATA_CLIENT_SECRET"]);
    }

    [Fact]
    public async Task TheThreeApis_TrustTheGenerator_AndTheOtherContextsDoNot()
    {
        var appHost = await CreateRunModelAsync();

        foreach (var api in Apis)
        {
            var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == api));
            Assert.Contains(environment, variable => variable.Key.StartsWith("CareBridge__Security__MachineClients__", StringComparison.Ordinal)
                && variable.Value == "carebridge-synthetic-data");
        }

        // Monitoring trusts the device simulator first: each client keeps its own index.
        var monitoring = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "monitoring"));
        Assert.Equal("carebridge-device-simulator", monitoring["CareBridge__Security__MachineClients__0"]);
        Assert.Equal("carebridge-synthetic-data", monitoring["CareBridge__Security__MachineClients__1"]);

        foreach (var name in new[] { "notifications", "audit", "insights", "bff" })
        {
            var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == name));
            Assert.DoesNotContain(environment.Keys, key => key.StartsWith("CareBridge__Security__MachineClients", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task PublishModel_DemoReset_IsAManuallyTriggeredJob_WithItsSecretFromKeyVault()
    {
        await using var appHost = await CreatePublishModelAsync();

        var reset = Assert.Single(appHost.Resources, resource => resource.Name == "demo-reset");
        Assert.True(reset.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
        Assert.False(reset.HasAnnotationOfType<ResourceCommandAnnotation>(), "no dashboard command in Azure");

        var environment = await GetEnvironmentAsync(reset);
        Assert.Equal("{synthetic-data-client-id.value}", environment["CareBridge__ClientCredentials__ClientId"]);
        Assert.Contains("synthetic-data-client-secret", environment["CareBridge__ClientCredentials__ClientSecret"], StringComparison.Ordinal);
        Assert.Equal("api://{entra-tenant-id.value}/carebridge-care-management/.default", environment["SyntheticData__CareManagement__Scope"]);
        Assert.Equal("api://{entra-tenant-id.value}/carebridge-monitoring/.default", environment["SyntheticData__Monitoring__Scope"]);
        Assert.Equal("api://{entra-tenant-id.value}/carebridge-coordination/.default", environment["SyntheticData__Coordination__Scope"]);

        // Nothing a person types in at deploy time is secret: the client ID is a plain parameter.
        var clientId = Assert.IsType<ParameterResource>(Assert.Single(appHost.Resources, resource => resource.Name == "synthetic-data-client-id"));
        Assert.False(clientId.Secret);

        foreach (var api in Apis)
        {
            var apiEnvironment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == api));
            Assert.Equal("{synthetic-data-client-id.value}", apiEnvironment["CareBridge__Security__MachineClients__0"]);
        }
    }

    [Fact]
    public void Bicep_DemoReset_IsAManualJob_ThatRunsOnceWithoutRetries()
    {
        var job = File.ReadAllText(Path.Combine(InfraDirectory(), "demo-reset", "demo-reset.bicep"));

        Assert.Contains("resource demo_reset 'Microsoft.App/jobs@", job, StringComparison.Ordinal);
        Assert.Contains("triggerType: 'Manual'", job, StringComparison.Ordinal);
        Assert.DoesNotContain("scheduleTriggerConfig", job, StringComparison.Ordinal);
        Assert.DoesNotContain("eventTriggerConfig", job, StringComparison.Ordinal);
        Assert.Contains("replicaRetryLimit: 0", job, StringComparison.Ordinal);
        Assert.Contains("parallelism: 1", job, StringComparison.Ordinal);
        Assert.Contains("keyVaultUrl: keyvault_synthetic_data_client_secret.properties.secretUri", job, StringComparison.Ordinal);
        Assert.DoesNotContain("@secure()", job, StringComparison.Ordinal);
        // It signs in to PostgreSQL with its own managed identity, never with a password.
        Assert.Contains("value: demo_reset_identity_outputs_clientid", job, StringComparison.Ordinal);
    }

    private static Task<IDistributedApplicationTestingBuilder> CreateRunModelAsync(params string[] arguments) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeWeb=false", .. arguments],
            TestContext.Current.CancellationToken);

    private static Task<IDistributedApplicationTestingBuilder> CreatePublishModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()],
            TestContext.Current.CancellationToken);

    private static string InfraDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine(directory.FullName, "infra", "azure");
    }

    // The publish operation renders references as expressions ({keycloak.bindings.http.url}) instead of resolving them,
    // so nothing has to be allocated or started.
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
