using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.JavaScript;
using CareBridge.Hosting;

namespace CareBridge.AppHost;

/// <summary>
/// The legacy v0.6 stack (ADR-013 strangler fig), kept running until the legacy cutover and then deleted. Ports and
/// configuration keys match the v0.6 services unchanged.
/// </summary>
internal static class LegacyStackExtensions
{
    /// <summary>
    /// Adds the legacy stack: RabbitMQ, the two services that are not cut over yet (audit and reporting), the gateway
    /// and, with <see cref="AppHostOptions.IncludeLegacyUi"/>, the legacy SPA. In run mode the BFF routes the legacy API
    /// paths to the gateway and serves the legacy SPA under <c>/legacy/</c>.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="options">The AppHost switches.</param>
    /// <param name="bff">The v2 BFF.</param>
    public static void AddLegacyStack(
        this IDistributedApplicationBuilder builder,
        AppHostOptions options,
        IResourceBuilder<DotnetProjectResource> bff)
    {
        // RabbitMQ user name is not a secret; the password is generated (no default "guest" account).
        var rabbitUser = builder.AddParameter("legacy-rabbitmq-user", "carebridge");
        var legacyRabbit = builder.AddRabbitMQ("legacy-rabbitmq", userName: rabbitUser)
            .WithManagementPlugin();

        // The remaining services keep their state in memory, so the legacy stack has no SQL Server, databases or EF Core
        // migrator any more. The case and care plan databases went with their services at the care-management cutover
        // (#68), the observation and care-gap databases at the monitoring cutover (#76), and the task, appointment and
        // notification databases, the last ones, with tools/db-migrator at the coordination cutover (#83).
        var auditService = builder.AddLegacyService("legacy-audit", "audit-service/CareBridge.AuditService", LegacyPorts.Audit, legacyRabbit);

        var reportingService = builder.AddLegacyService("legacy-reporting", "reporting-service/CareBridge.ReportingService", LegacyPorts.Reporting, legacyRabbit);

        // Legacy gateway/BFF: downstream URLs come from the AppHost instead of appsettings.Development.json.
        var gateway = builder.AddDotnetProject("legacy-gateway", "../../gateway/CareBridge.Gateway/CareBridge.Gateway.csproj")
            .WithHttpEndpoint(port: options.LegacyGatewayPort, name: "http")
            .WithHttpHealthCheck("/ready")
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
            .WithDownstream("ReportingService", reportingService)
            .WithDownstream("AuditService", auditService);

        // The legacy gateway's mock user (finding F2) is switched off: the BFF in front of it requires a real session,
        // and neither the gateway nor the legacy services read the principal it fabricated.
        gateway.WithEnvironment("Auth__UseMockAuth", "false");

        // The legacy pages keep working through the BFF until the cutovers: the BFF routes the legacy API paths
        // (/api/dashboard, /api/audit, /api/cases/{caseId}/timeline, ...; BffLegacyOptions.DefaultApiPaths) to the
        // gateway for signed-in users, without a token or user identity. The legacy stack is local only, so the
        // published BFF has no legacy routes.
        if (builder.ExecutionContext.IsRunMode)
        {
            bff.WithLegacyGateway(gateway);
        }

        // Legacy React SPA (Vite dev server), served by the BFF under /legacy/ on the BFF's origin: the API calls are
        // same-origin, carry the session cookie and X-CSRF, and need no CORS.
        if (options.IncludeLegacyUi)
        {
            var legacyUi = builder.AddViteApp("legacy-ui", "../../web/carebridge-ui")
                .WithNpm(install: true)
                .WithEndpoint("http", endpoint => endpoint.Port = LegacyPorts.Ui)
                .WithEnvironment("CAREBRIDGE_LEGACY_UI_BASE", $"{LegacyPorts.UiPathBase}/")
                .WithEnvironment("VITE_API_URL", string.Empty);
            if (builder.ExecutionContext.IsRunMode)
            {
                bff.WithLegacyUi(legacyUi);
            }
        }
    }
}
