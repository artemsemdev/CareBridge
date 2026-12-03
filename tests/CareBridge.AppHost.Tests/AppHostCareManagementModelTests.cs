using Aspire.Hosting.Azure;
using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The Care Management context in the AppHost model (#63): its database, migrator and API (AddCareBridgeContext), its
/// messaging and identity, and its route through the BFF. Builds the model without starting it, so no Docker.
/// </summary>
public sealed class AppHostCareManagementModelTests
{
    [Fact]
    public async Task CareManagement_HasItsDatabase_AndTheApiStartsAfterItsMigratorHasFinished()
    {
        var appHost = await CreateRunModelAsync();

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "care-management");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "care-management-migrator");
        Assert.Single(appHost.Resources, resource => resource.Name == "care-management-db");

        Assert.Contains(api.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == migrator && wait.WaitType == WaitType.WaitForCompletion);
        Assert.Contains("ConnectionStrings__care-management-db", (await GetEnvironmentAsync(api)).Keys);
        Assert.Contains("ConnectionStrings__care-management-db", (await GetEnvironmentAsync(migrator)).Keys);
    }

    [Fact]
    public async Task CareManagement_Api_UsesTheServiceBus_AndTrustsTheRealmForItsOwnAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "care-management"));

        Assert.Contains("ConnectionStrings__messaging", environment.Keys);
        Assert.Contains("keycloak", environment["CareBridge__Security__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-care-management", environment["CareBridge__Security__Audience"]);
        Assert.Equal("carebridge-bff", environment["CareBridge__Security__AuthorizedParty"]);
    }

    [Fact]
    public async Task Bff_RoutesCareManagement_WithATokenForItsAudience()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "bff"));

        Assert.Equal("carebridge-care-management", environment["Bff__Contexts__care-management__Audience"]);
        Assert.Contains(environment.Keys, key => key.StartsWith("services__care-management__", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishModel_CareManagement_HasNoKeycloakReference_AndItsMigratorIsAContainerAppsJob()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath()],
            cancellationToken);

        var api = Assert.Single(appHost.Resources, resource => resource.Name == "care-management");
        var migrator = Assert.Single(appHost.Resources, resource => resource.Name == "care-management-migrator");

        // Keycloak never goes to Azure; the API's Entra configuration follows in M3 (docs/architecture/identity.md).
        Assert.DoesNotContain(await GetEnvironmentAsync(api), variable => variable.Value.Contains("keycloak", StringComparison.Ordinal));
        Assert.True(migrator.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
        Assert.False(api.HasAnnotationOfType<AzureContainerAppJobCustomizationAnnotation>());
    }

    private static Task<IDistributedApplicationTestingBuilder> CreateRunModelAsync() =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeLegacy=false", "--AppHost:IncludeWeb=false"],
            TestContext.Current.CancellationToken);

    // The publish operation renders references as expressions ({keycloak.bindings.http.url}, {care-management-db.connectionString})
    // instead of resolving them, so nothing has to be allocated or started.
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
