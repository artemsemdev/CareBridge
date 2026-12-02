using Aspire.Hosting.JavaScript;
using CareBridge.AppHost;
using CareBridge.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Every credential below is an Aspire parameter. Passwords are generated on first run and saved in the
// AppHost's user secrets (UserSecretsId "carebridge-apphost"), so no credential is ever written to a tracked file.
var options = AppHostOptions.From(builder.Configuration);

// ------------------------------------------------------------------------------------------------
// v2 infrastructure (rewrite plan §3.2). The v2 bounded contexts reference these as they are built.
// ------------------------------------------------------------------------------------------------

// PostgreSQL 18: one server, one database per bounded context (ADR-015). Each context is added with
// builder.AddCareBridgeContext("<name>", "<api.csproj>", "<migrator.csproj>") (CareBridge.Hosting), which creates
// its database here, runs its migrator and starts its API only after the migrator has succeeded (#38).
// A container locally, an Azure PostgreSQL Flexible Server when published (#57).
var postgres = builder.AddCareBridgePostgres(options.PersistData);

// Azure Service Bus: the emulator locally, a real namespace when deployed (ADR-016, ADR-017).
// Topics and subscriptions are declared here as the contexts that publish and consume them are built.
var messaging = builder.AddAzureServiceBus("messaging")
    .RunAsEmulator(emulator => emulator
        // The emulator stores its state in SQL Server; on arm64 that has to be Azure SQL Edge (see below).
        .WithSqlServer(sql => sql.WithPlatformCompatibleImage(options.UseAzureSqlEdge)));

// Keycloak: local OIDC identity provider (ADR-018, #48). Imports infra/keycloak/carebridge-realm.json on every start:
// the realm roles, the BFF client, one audience per context and the four demo personas. The persona passwords, the
// BFF client secret and the admin password are generated secret parameters. AppHost:BffUrl sets the BFF client's
// redirect URIs; the BFF references the returned authority and client secret (#49).
// Every v2 context trusts the realm through .WithCareBridgeIdentity(identity) on AddCareBridgeContext (#50): the
// authority, its audience carebridge-<context> and the BFF as the only authorized party. Without them it does not start.
var identity = builder.AddCareBridgeKeycloak("../../../infra/keycloak/carebridge-realm.json", options.BffUrl);

// Mailpit: local SMTP server with a web inbox, for notification e-mails.
builder.AddMailPit("mailpit");

// v2 React SPA (src/Frontend, #51) on the Vite dev server, with the pnpm version pinned in its package.json. The
// installer resource ("web-installer") runs `pnpm install --frozen-lockfile` first, so it never rewrites the lockfile.
// The BFF (#49, ADR-018) serves the SPA from its own origin: this dev server behind the BFF in run mode (open
// AppHost:BffUrl, https://localhost:7100), and the `pnpm build` output inside the BFF's image when published.
IResourceBuilder<ViteAppResource>? web = null;
if (options.IncludeWeb)
{
    web = builder.AddViteApp("web", "../../Frontend")
        .WithPnpm(install: true, installArgs: ["--frozen-lockfile"]);
}

// BFF (#49, ADR-018 §1): OIDC session with the realm above, YARP to the context APIs (each context adds
// bff.WithContextRoute(context.Api) when it ships) and, until each cutover, to the legacy gateway below. Its
// sessions and Data Protection keys live in its own database, "bff-db", migrated by "bff-migrator".
var bff = builder.AddCareBridgeBff(
    "../../Bff/CareBridge.Bff/CareBridge.Bff.csproj",
    "../../Bff/CareBridge.Bff.Migrator/CareBridge.Bff.Migrator.csproj",
    options.BffUrl,
    postgres).Bff;

if (builder.ExecutionContext.IsRunMode)
{
    bff.WithKeycloak(identity);
    if (web is not null)
    {
        bff.WithSpaDevServer(web);
    }
}
else
{
    // Entra External ID replaces Keycloak in Azure (ADR-018 §2); #60 replaces the client secret parameter.
    bff.WithIdentityProviderParameters();
    if (web is not null)
    {
        // The `pnpm build` output goes into the BFF's image, which serves it as static files from wwwroot.
        bff.PublishWithContainerFiles(web, "./wwwroot");
    }
}

// ------------------------------------------------------------------------------------------------
// Legacy v0.6 stack (ADR-013 strangler fig). Kept running until the legacy cutover, then deleted.
// Ports, connection-string names and configuration keys match the v0.6 services unchanged.
// ------------------------------------------------------------------------------------------------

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
// them when SQL Server is ready; the connection-string names (CaseDb, ...) are set in WithDatabase below.
var caseDb = legacySql.AddDatabase("legacy-case-db", "carebridge-case-db");
var carePlanDb = legacySql.AddDatabase("legacy-careplan-db", "carebridge-careplan-db");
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
    .WaitFor(caseDb)
    .WaitFor(carePlanDb)
    .WaitFor(observationDb)
    .WaitFor(careGapDb)
    .WaitFor(taskDb)
    .WaitFor(appointmentDb)
    .WaitFor(notificationDb);

var caseService = builder.AddLegacyService("legacy-case", "case-service/CareBridge.CaseService", LegacyPorts.Case, legacyRabbit)
    .WithDatabase(caseDb, "CaseDb", migrator);

var carePlanService = builder.AddLegacyService("legacy-careplan", "careplan-service/CareBridge.CarePlanService", LegacyPorts.CarePlan, legacyRabbit)
    .WithDatabase(carePlanDb, "CarePlanDb", migrator);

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

// Care plan and care-gap engine call each other synchronously (Services:* keys). Endpoint references
// resolve without waiting, so the cycle does not block startup.
carePlanService.WithEnvironment("Services__CareGapEngine", careGapEngine.GetEndpoint("http"));
careGapEngine.WithEnvironment("Services__CarePlanService", carePlanService.GetEndpoint("http"));

// Legacy gateway/BFF: downstream URLs come from the AppHost instead of appsettings.Development.json.
var gateway = builder.AddDotnetProject("legacy-gateway", "../../gateway/CareBridge.Gateway/CareBridge.Gateway.csproj")
    .WithHttpEndpoint(port: options.LegacyGatewayPort, name: "http")
    .WithHttpHealthCheck("/ready")
    .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
    .WithDownstream("CaseService", caseService)
    .WithDownstream("CarePlanService", carePlanService)
    .WithDownstream("ObservationService", observationService)
    .WithDownstream("CareGapEngine", careGapEngine)
    .WithDownstream("TaskService", taskService)
    .WithDownstream("AppointmentService", appointmentService)
    .WithDownstream("ReportingService", reportingService)
    .WithDownstream("AuditService", auditService)
    // The gateway does not proxy the notification service, but the v0.6 stack is only complete with it running.
    .WaitFor(notificationService);

// The legacy gateway's mock user (finding F2) is switched off: the BFF in front of it requires a real session, and
// neither the gateway nor the legacy services read the principal it fabricated.
gateway.WithEnvironment("Auth__UseMockAuth", "false");

// The legacy pages keep working through the BFF until the cutovers: the BFF routes the legacy API paths
// (/api/cases, /api/alerts, ...) to the gateway for signed-in users, without a token or user identity. The legacy
// stack is local only, so the published BFF has no legacy routes.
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

// ------------------------------------------------------------------------------------------------
// Azure landing zone (ADR-017, #57). Only `aspire publish` and `aspire deploy` see this block; `aspire run` is
// unchanged. The generated Bicep for the dev environment is committed in infra/azure (docs/deployment/azure.md).
// ------------------------------------------------------------------------------------------------

// Local-only resources never go to Azure: the legacy v0.6 stack (deleted at its cutovers, rewrite plan §4), Keycloak
// (Entra External ID replaces it in Azure, ADR-018) and Mailpit. The v2 SPA ("web") stays in the model because the
// BFF consumes it (PublishWithContainerFiles above): Aspire builds it only to copy its output into the BFF's image and
// deploys no app for it.
builder.ExcludeFromAzure(resource =>
    resource.Name.StartsWith("legacy-", StringComparison.Ordinal)
    || resource.Name is "keycloak" or "mailpit");

builder.AddCareBridgeAzureLandingZone(postgres, messaging);

builder.Build().Run();
