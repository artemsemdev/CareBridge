using System.Runtime.InteropServices;
using CareBridge.Hosting;
using Microsoft.Extensions.Configuration;

namespace CareBridge.AppHost;

/// <summary>
/// Switches for the AppHost, read from the <c>AppHost</c> configuration section (appsettings.json,
/// user secrets, environment variables such as <c>AppHost__StartDeviceSimulator</c>, or command-line arguments).
/// </summary>
/// <param name="IncludeWeb">Run the v2 React SPA, resource <c>web</c> (needs Node.js and pnpm). Default <see langword="true"/>.</param>
/// <param name="PersistData">Keep PostgreSQL data in Docker volumes between runs. Default <see langword="true"/>.</param>
/// <param name="BffUrl">
/// Base URL of the v2 BFF as the browser sees it (#49). It sets the redirect URIs of the <c>carebridge-bff</c> client in
/// the Keycloak realm. Default <c>https://localhost:7100</c>.
/// </param>
/// <param name="UseAzureSqlEdge">
/// Use Azure SQL Edge instead of SQL Server 2022 for the SQL Server behind the Service Bus emulator. Defaults to
/// <see langword="true"/> on arm64 hosts, where the amd64-only SQL Server image crashes under QEMU emulation.
/// </param>
/// <param name="StartDeviceSimulator">
/// Start the device simulator (#73, resource <c>device-simulator</c>) with the AppHost. Default <see langword="false"/>:
/// it is in the dashboard but starts only from its Start button (tools/DeviceSimulator/README.md). Run mode only.
/// </param>
/// <param name="DemoSignIn">
/// Turn on the BFF's one-click sign-in as a demo persona on the landing page (#100, <c>Bff:DemoSignIn</c>). Default
/// <see langword="true"/>: a local run is a demo. Run mode only; a published BFF never has it.
/// </param>
/// <param name="ServiceBusEmulatorRestartAfter">
/// How long the Service Bus emulator may take to become healthy after its container starts before the AppHost restarts
/// it, once (#276, CareBridgeServiceBusEmulatorWatchdog). Default 3 minutes; zero turns the restart off. Run mode only.
/// </param>
/// <param name="GenerateDemoData">
/// Run the synthetic data generator (#99, resource <c>demo-reset</c>) as soon as the APIs are up, which empties the demo
/// data and populates the synthetic demo dataset. Default <see langword="false"/>: it waits in the dashboard for its
/// <b>Reset demo data</b> command (tools/SyntheticData/README.md). Run mode only.
/// </param>
/// <param name="PublishTarget">
/// What <c>aspire publish</c> generates (#116): <see cref="AppHostPublishTarget.Azure"/>, the Bicep in infra/azure
/// (default), or <see cref="AppHostPublishTarget.Kubernetes"/>, the Helm chart in deploy/kubernetes. Publish mode only.
/// </param>
internal sealed record AppHostOptions(
    bool IncludeWeb,
    bool PersistData,
    Uri BffUrl,
    bool UseAzureSqlEdge,
    bool StartDeviceSimulator,
    bool DemoSignIn,
    TimeSpan ServiceBusEmulatorRestartAfter,
    bool GenerateDemoData,
    AppHostPublishTarget PublishTarget)
{
    public const string SectionName = "AppHost";

    public static readonly Uri DefaultBffUrl = new("https://localhost:7100");

    public static AppHostOptions From(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);

        return new AppHostOptions(
            IncludeWeb: section.GetValue(nameof(IncludeWeb), true),
            PersistData: section.GetValue(nameof(PersistData), true),
            BffUrl: section.GetValue(nameof(BffUrl), DefaultBffUrl) ?? DefaultBffUrl,
            UseAzureSqlEdge: section.GetValue(nameof(UseAzureSqlEdge), RuntimeInformation.OSArchitecture == Architecture.Arm64),
            StartDeviceSimulator: section.GetValue(nameof(StartDeviceSimulator), false),
            DemoSignIn: section.GetValue(nameof(DemoSignIn), true),
            ServiceBusEmulatorRestartAfter: section.GetValue(
                nameof(ServiceBusEmulatorRestartAfter),
                CareBridgeServiceBusEmulatorWatchdog.DefaultRestartAfter),
            GenerateDemoData: section.GetValue(nameof(GenerateDemoData), false),
            PublishTarget: section.GetValue(nameof(PublishTarget), AppHostPublishTarget.Azure));
    }
}

/// <summary>What <c>aspire publish</c> generates from the AppHost (<c>AppHost:PublishTarget</c>, #116).</summary>
internal enum AppHostPublishTarget
{
    /// <summary>Azure Container Apps and the managed services, as Bicep (infra/azure, ADR-017).</summary>
    Azure,

    /// <summary>A Helm chart of CareBridge's workloads for any Kubernetes cluster (deploy/kubernetes, docs/deployment/kubernetes.md).</summary>
    Kubernetes,
}
