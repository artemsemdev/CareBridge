using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.JavaScript;
using CareBridge.Hosting;

namespace CareBridge.AppHost;

/// <summary>
/// The legacy v0.6 stack (ADR-013 strangler fig), kept running until the legacy cutover and then deleted. Ports,
/// connection-string names and configuration keys match the v0.6 services unchanged.
/// </summary>
internal static class LegacyStackExtensions
{
    /// <summary>
    /// Adds the legacy stack: SQL Server with one database per service, RabbitMQ, the EF Core migrator, the seven
    /// services that are not cut over yet, the gateway and, with <see cref="AppHostOptions.IncludeLegacyUi"/>, the legacy SPA. In run mode the
    /// BFF routes the legacy API paths to the gateway and serves the legacy SPA under <c>/legacy/</c>.
    /// </summary>
    /// <param name="builder">The AppHost builder.</param>
    /// <param name="options">The AppHost switches.</param>
    /// <param name="bff">The v2 BFF.</param>
    public static void AddLegacyStack(
        this IDistributedApplicationBuilder builder,
        AppHostOptions options,
        IResourceBuilder<DotnetProjectResource> bff)
    {
        var legacySql = builder.AddSqlServer("legacy-sql")
            .WithPlatformCompatibleImage(options.UseAzureSqlEdge);
        if (options.PersistData)
        {
            legacySql.WithDataVolume();
        }

        // RabbitMQ user name is not a secret; the password is generated (no default "guest" account).
        var rabbitUser = builder.AddParameter("legacy-rabbitmq-user", "carebridge");
        var legacyRabbit = builder.AddRabbitMQ("legacy-rabbitmq", userName: rabbitUser)
            .WithManagementPlugin();

        // One database per service, with the v0.6 physical names (tools/db-migrator/appsettings.json). Aspire creates
        // them when SQL Server is ready; the connection-string names (TaskDb, ...) are set in WithDatabase below. The case
        // and care plan databases went with their services at the care-management cutover (#68).
        var observationDb = legacySql.AddDatabase("legacy-observation-db", "carebridge-observation-db");
        var careGapDb = legacySql.AddDatabase("legacy-caregap-db", "carebridge-caregap-db");
        var taskDb = legacySql.AddDatabase("legacy-task-db", "carebridge-task-db");
        var appointmentDb = legacySql.AddDatabase("legacy-appointment-db", "carebridge-appointment-db");
        var notificationDb = legacySql.AddDatabase("legacy-notification-db", "carebridge-notification-db");

        // v0.6 creates its schema with EF Core migrations applied by tools/db-migrator. It runs once per start,
        // after the databases exist; the services wait for it to complete successfully.
        var sqlEndpoint = legacySql.Resource.PrimaryEndpoint;
        var migrator = builder.AddDotnetProject("legacy-db-migrator", "../../../tools/db-migrator/CareBridge.DbMigrator/CareBridge.DbMigrator.csproj")
            .WithEnvironment("SqlServer__Host", ReferenceExpression.Create(
                $"{sqlEndpoint.Property(EndpointProperty.Host)},{sqlEndpoint.Property(EndpointProperty.Port)}"))
            .WithEnvironment("SqlServer__UserId", legacySql.Resource.UserNameReference)
            .WithEnvironment("SQL_SA_PASSWORD", legacySql.Resource.PasswordParameter)
            .WaitFor(observationDb)
            .WaitFor(careGapDb)
            .WaitFor(taskDb)
            .WaitFor(appointmentDb)
            .WaitFor(notificationDb);

        var observationService = builder.AddLegacyService("legacy-observation", "observation-service/CareBridge.ObservationService", LegacyPorts.Observation, legacyRabbit)
            .WithDatabase(observationDb, "ObservationDb", migrator);

        var careGapEngine = builder.AddLegacyService("legacy-caregap", "caregap-engine/CareBridge.CareGapEngine", LegacyPorts.CareGap, legacyRabbit)
            .WithDatabase(careGapDb, "CareGapDb", migrator);

        var taskService = builder.AddLegacyService("legacy-task", "task-service/CareBridge.TaskService", LegacyPorts.Task, legacyRabbit)
            .WithDatabase(taskDb, "TaskDb", migrator);

        var appointmentService = builder.AddLegacyService("legacy-appointment", "appointment-service/CareBridge.AppointmentService", LegacyPorts.Appointment, legacyRabbit)
            .WithDatabase(appointmentDb, "AppointmentDb", migrator);

        var notificationService = builder.AddLegacyService("legacy-notification", "notification-service/CareBridge.NotificationService", LegacyPorts.Notification, legacyRabbit)
            .WithDatabase(notificationDb, "NotificationDb", migrator);

        var auditService = builder.AddLegacyService("legacy-audit", "audit-service/CareBridge.AuditService", LegacyPorts.Audit, legacyRabbit);

        var reportingService = builder.AddLegacyService("legacy-reporting", "reporting-service/CareBridge.ReportingService", LegacyPorts.Reporting, legacyRabbit);

        // Legacy gateway/BFF: downstream URLs come from the AppHost instead of appsettings.Development.json.
        var gateway = builder.AddDotnetProject("legacy-gateway", "../../gateway/CareBridge.Gateway/CareBridge.Gateway.csproj")
            .WithHttpEndpoint(port: options.LegacyGatewayPort, name: "http")
            .WithHttpHealthCheck("/ready")
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
            .WithDownstream("ObservationService", observationService)
            .WithDownstream("CareGapEngine", careGapEngine)
            .WithDownstream("TaskService", taskService)
            .WithDownstream("AppointmentService", appointmentService)
            .WithDownstream("ReportingService", reportingService)
            .WithDownstream("AuditService", auditService)
            // The gateway does not proxy the notification service, but the v0.6 stack is only complete with it running.
            .WaitFor(notificationService);

        // The legacy gateway's mock user (finding F2) is switched off: the BFF in front of it requires a real session,
        // and neither the gateway nor the legacy services read the principal it fabricated.
        gateway.WithEnvironment("Auth__UseMockAuth", "false");

        // The legacy pages keep working through the BFF until the cutovers: the BFF routes the legacy API paths
        // (/api/alerts, /api/tasks, /api/cases/{caseId}/observations, ...; BffLegacyOptions.DefaultApiPaths) to the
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
