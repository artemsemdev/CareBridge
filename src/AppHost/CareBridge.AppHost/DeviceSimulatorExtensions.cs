using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using CareBridge.Hosting;

namespace CareBridge.AppHost;

/// <summary>
/// The remote-monitoring device simulator (#73, tools/DeviceSimulator): live demo readings for the synthetic demo
/// caseload, recorded through monitoring's batch API with the simulator's own client credentials identity.
/// </summary>
internal static class DeviceSimulatorExtensions
{
    /// <summary>The resource name.</summary>
    public const string ResourceName = "device-simulator";

    /// <summary>
    /// Adds the simulator in run mode: it calls the monitoring API directly through service discovery (not through the
    /// BFF), with a token of the realm's <c>carebridge-device-simulator</c> client, and waits for monitoring and Keycloak.
    /// Monitoring trusts that client besides the BFF (<c>CareBridge:Security:MachineClients</c>).
    /// </summary>
    /// <remarks>
    /// Opt-in: with <see cref="AppHostOptions.StartDeviceSimulator"/> false (the default) the resource is added with
    /// <c>WithExplicitStart</c>, so it shows in the dashboard and starts with its Start button. A plain <c>aspire run</c>,
    /// the AppHost tests and the end-to-end smoke tests then record no device readings and need no extra start-up time,
    /// while the demo is one click away. <c>AppHost__StartDeviceSimulator=true</c> starts it with everything else.
    /// Not in the publish model: the simulator is a local demo tool, and its Entra counterpart is documented, not wired
    /// (infra/entra/README.md).
    /// </remarks>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="monitoring">The monitoring context, which receives the readings.</param>
    /// <param name="keycloak">The local identity provider.</param>
    /// <param name="startWithAppHost">Whether it starts with the AppHost instead of on demand.</param>
    /// <returns>The simulator.</returns>
    public static IResourceBuilder<DotnetProjectResource> AddDeviceSimulator(
        this IDistributedApplicationBuilder builder,
        CareBridgeContextResources monitoring,
        CareBridgeIdentityResources keycloak,
        bool startWithAppHost)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(monitoring);
        ArgumentNullException.ThrowIfNull(keycloak);

        monitoring.TrustMachineClient(CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId);

        // Launch profiles are not committed (.gitignore), so every setting comes from here and its appsettings.json. Its
        // only endpoint serves the ServiceDefaults health probes.
        var simulator = builder.AddDotnetProject(ResourceName, "../../../tools/DeviceSimulator/CareBridge.DeviceSimulator.csproj", options => options.ExcludeLaunchProfile = true)
            .WithHttpEndpoint(name: CareBridgeHostingExtensions.HttpEndpointName)
            .WithHttpHealthCheck(CareBridgeHostingExtensions.ReadinessPath)
            .WithReference(monitoring.Api)
            .WaitFor(monitoring.Api)
            .WithCareBridgeClientCredentials(keycloak, CareBridgeIdentityHostingExtensions.DeviceSimulatorClientId);

        if (!startWithAppHost)
        {
            simulator.WithExplicitStart();
        }

        return simulator;
    }
}
