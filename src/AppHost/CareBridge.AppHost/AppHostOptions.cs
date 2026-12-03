using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;

namespace CareBridge.AppHost;

/// <summary>
/// Switches for the AppHost, read from the <c>AppHost</c> configuration section (appsettings.json,
/// user secrets, environment variables such as <c>AppHost__LegacyGatewayPort</c>, or command-line arguments).
/// </summary>
/// <param name="IncludeWeb">Run the v2 React SPA, resource <c>web</c> (needs Node.js and pnpm). Default <see langword="true"/>.</param>
/// <param name="IncludeLegacy">
/// Run the legacy v0.6 stack: SQL Server, RabbitMQ, the migrator, the services, the gateway and, with
/// <paramref name="IncludeLegacyUi"/>, the legacy SPA. Without it the BFF has no legacy routes. Default
/// <see langword="true"/>; the end-to-end smoke tests (tests/e2e, #56) switch it off to start faster.
/// </param>
/// <param name="IncludeLegacyUi">
/// Run the legacy React SPA (needs Node.js and npm). Default <see langword="true"/>; ignored without
/// <paramref name="IncludeLegacy"/>.
/// </param>
/// <param name="PersistData">Keep PostgreSQL and legacy SQL Server data in Docker volumes between runs. Default <see langword="true"/>.</param>
/// <param name="LegacyGatewayPort">Host port of the legacy gateway. Default 5000, the v0.6 port.</param>
/// <param name="BffUrl">
/// Base URL of the v2 BFF as the browser sees it (#49). It sets the redirect URIs of the <c>carebridge-bff</c> client in
/// the Keycloak realm. Default <c>https://localhost:7100</c>.
/// </param>
/// <param name="UseAzureSqlEdge">
/// Use Azure SQL Edge instead of SQL Server 2022 for every SQL Server container. Defaults to <see langword="true"/>
/// on arm64 hosts, where the amd64-only SQL Server image crashes under QEMU emulation.
/// </param>
/// <param name="StartDeviceSimulator">
/// Start the device simulator (#73, resource <c>device-simulator</c>) with the AppHost. Default <see langword="false"/>:
/// it is in the dashboard but starts only from its Start button (tools/DeviceSimulator/README.md). Run mode only.
/// </param>
internal sealed record AppHostOptions(
    bool IncludeWeb,
    bool IncludeLegacy,
    bool IncludeLegacyUi,
    bool PersistData,
    int LegacyGatewayPort,
    Uri BffUrl,
    bool UseAzureSqlEdge,
    bool StartDeviceSimulator)
{
    public const string SectionName = "AppHost";

    public static readonly Uri DefaultBffUrl = new("https://localhost:7100");

    public static AppHostOptions From(IConfiguration configuration)
    {
        var section = configuration.GetSection(SectionName);

        return new AppHostOptions(
            IncludeWeb: section.GetValue(nameof(IncludeWeb), true),
            IncludeLegacy: section.GetValue(nameof(IncludeLegacy), true),
            IncludeLegacyUi: section.GetValue(nameof(IncludeLegacyUi), true),
            PersistData: section.GetValue(nameof(PersistData), true),
            LegacyGatewayPort: section.GetValue(nameof(LegacyGatewayPort), LegacyPorts.Gateway),
            BffUrl: section.GetValue(nameof(BffUrl), DefaultBffUrl) ?? DefaultBffUrl,
            UseAzureSqlEdge: section.GetValue(nameof(UseAzureSqlEdge), RuntimeInformation.OSArchitecture == Architecture.Arm64),
            StartDeviceSimulator: section.GetValue(nameof(StartDeviceSimulator), false));
    }
}

/// <summary>
/// Host ports of the v0.6 stack (CLAUDE.md, docs/developer/local-development.md). 5010 and 5020 were the case and care
/// plan services, deleted at the care-management cutover (#68); 5030 and 5040 the observation service and the care-gap
/// engine, deleted at the monitoring cutover (#76).
/// </summary>
internal static class LegacyPorts
{
    public const int Gateway = 5000;
    public const int Task = 5050;
    public const int Appointment = 5060;
    public const int Notification = 5070;
    public const int Audit = 5080;
    public const int Reporting = 5090;

    /// <summary>The legacy Vite dev server port. The browser reaches it through the BFF only.</summary>
    public const int Ui = 3000;

    /// <summary>The path under which the BFF serves the legacy SPA.</summary>
    public const string UiPathBase = "/legacy";
}
