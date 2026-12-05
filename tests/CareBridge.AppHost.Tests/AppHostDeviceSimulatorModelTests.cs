using Microsoft.Extensions.Logging.Abstractions;

namespace CareBridge.AppHost.Tests;

/// <summary>
/// The device simulator in the AppHost model (#73): run mode only, opt-in, wired to monitoring through service discovery
/// and to the realm with its own client credentials, and trusted by monitoring as a machine client. Builds the model
/// without starting it, so no Docker.
/// </summary>
public sealed class AppHostDeviceSimulatorModelTests
{
    [Fact]
    public async Task DeviceSimulator_ByDefault_WaitsForItsStartButton()
    {
        var appHost = await CreateRunModelAsync();

        var simulator = Assert.Single(appHost.Resources, resource => resource.Name == "device-simulator");

        Assert.True(simulator.HasAnnotationOfType<ExplicitStartupAnnotation>(), "the simulator is opt-in: WithExplicitStart");
    }

    [Fact]
    public async Task DeviceSimulator_WithStartDeviceSimulator_StartsWithTheAppHost()
    {
        var appHost = await CreateRunModelAsync("--AppHost:StartDeviceSimulator=true");

        var simulator = Assert.Single(appHost.Resources, resource => resource.Name == "device-simulator");

        Assert.False(simulator.HasAnnotationOfType<ExplicitStartupAnnotation>());
    }

    [Fact]
    public async Task DeviceSimulator_CallsMonitoringDirectly_AndWaitsForItAndForKeycloak()
    {
        var appHost = await CreateRunModelAsync();

        var simulator = Assert.Single(appHost.Resources, resource => resource.Name == "device-simulator");
        var monitoring = Assert.Single(appHost.Resources, resource => resource.Name == "monitoring");
        var keycloak = Assert.Single(appHost.Resources, resource => resource.Name == "keycloak");
        var environment = await GetEnvironmentAsync(simulator);

        // Service discovery of monitoring itself (https+http://monitoring in its appsettings.json), not the BFF.
        Assert.Contains(environment.Keys, key => key.StartsWith("services__monitoring__", StringComparison.Ordinal));
        Assert.DoesNotContain(environment.Keys, key => key.StartsWith("services__bff__", StringComparison.Ordinal));
        Assert.Contains(simulator.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == monitoring);
        Assert.Contains(simulator.Annotations.OfType<WaitAnnotation>(), wait => wait.Resource == keycloak);
        Assert.True(simulator.TryGetAnnotationsOfType<HealthCheckAnnotation>(out var healthChecks) && healthChecks.Any());
    }

    [Fact]
    public async Task DeviceSimulator_GetsItsClientCredentials_WithTheSecretAsAGeneratedSecretParameter()
    {
        var appHost = await CreateRunModelAsync();

        var environment = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "device-simulator"));

        Assert.Contains("keycloak", environment["CareBridge__ClientCredentials__Authority"], StringComparison.Ordinal);
        Assert.EndsWith("/realms/carebridge", environment["CareBridge__ClientCredentials__Authority"], StringComparison.Ordinal);
        Assert.Equal("carebridge-device-simulator", environment["CareBridge__ClientCredentials__ClientId"]);
        Assert.Equal("{keycloak-device-simulator-secret.value}", environment["CareBridge__ClientCredentials__ClientSecret"]);
        Assert.Equal("true", environment["CareBridge__ClientCredentials__AllowHttpMetadata"]);

        var secret = Assert.IsType<ParameterResource>(Assert.Single(appHost.Resources, resource => resource.Name == "keycloak-device-simulator-secret"));
        Assert.True(secret.Secret);
        // Generated on first run and kept in the AppHost's user secrets, never in a tracked file.
        Assert.NotNull(secret.Default);

        // Keycloak imports the realm with the same secret, for the client's ${CAREBRIDGE_DEVICE_SIMULATOR_CLIENT_SECRET}.
        var keycloak = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "keycloak"));
        Assert.Equal("{keycloak-device-simulator-secret.value}", keycloak["CAREBRIDGE_DEVICE_SIMULATOR_CLIENT_SECRET"]);
    }

    [Fact]
    public async Task Monitoring_TrustsTheDeviceSimulator_AndCareManagementDoesNot()
    {
        var appHost = await CreateRunModelAsync();

        var monitoring = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "monitoring"));
        var careManagement = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "care-management"));

        Assert.Equal("carebridge-device-simulator", monitoring["CareBridge__Security__MachineClients__0"]);
        Assert.Equal("carebridge-bff", monitoring["CareBridge__Security__AuthorizedParty"]);
        // Care management trusts the synthetic data generator (#99) only, never the device simulator.
        Assert.DoesNotContain(careManagement, variable => variable.Key.StartsWith("CareBridge__Security__MachineClients", StringComparison.Ordinal)
            && variable.Value == "carebridge-device-simulator");
    }

    [Fact]
    public async Task PublishModel_HasNoDeviceSimulator_AndMonitoringTrustsTheBffAndTheDemoResetOnly()
    {
        await using var appHost = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--operation", "publish", "--publisher", "default", "--environment", "dev", "--output-path", Path.GetTempPath(),
                "--AppHost:StartDeviceSimulator=true"],
            TestContext.Current.CancellationToken);

        Assert.DoesNotContain(appHost.Resources, resource => resource.Name is "device-simulator" or "keycloak-device-simulator-secret");
        var monitoring = await GetEnvironmentAsync(Assert.Single(appHost.Resources, resource => resource.Name == "monitoring"));
        // Its only machine client in Azure is the demo reset's app registration (#99).
        var machineClient = Assert.Single(monitoring, variable => variable.Key.StartsWith("CareBridge__Security__MachineClients", StringComparison.Ordinal));
        Assert.Equal("CareBridge__Security__MachineClients__0", machineClient.Key);
        Assert.Equal("{synthetic-data-client-id.value}", machineClient.Value);
    }

    private static Task<IDistributedApplicationTestingBuilder> CreateRunModelAsync(params string[] arguments) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.CareBridge_AppHost>(
            ["--AppHost:IncludeWeb=false", .. arguments],
            TestContext.Current.CancellationToken);

    // The publish operation renders references as expressions ({keycloak.bindings.http.url}, {monitoring.bindings.http.url})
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
