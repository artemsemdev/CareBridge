using Aspire.Hosting.Azure;
using Aspire.Hosting.JavaScript;
using CareBridge.AppHost;
using CareBridge.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

// Every credential below is an Aspire parameter. Passwords are generated on first run and saved in the
// AppHost's user secrets (UserSecretsId "carebridge-apphost"), so no credential is ever written to a tracked file.
var options = AppHostOptions.From(builder.Configuration);

// The Kubernetes target (#116, docs/deployment/kubernetes.md): `aspire publish` with AppHost:PublishTarget=Kubernetes
// writes a Helm chart of CareBridge's workloads (deploy/kubernetes) instead of the Azure Bicep. PostgreSQL, the identity
// provider, the Service Bus namespace and the SMTP server are then dependencies the cluster provides, reached through the
// chart's values. Added first: the CareBridge.Hosting helpers check for it as the resources are added.
var kubernetes = builder.ExecutionContext.IsPublishMode && options.PublishTarget == AppHostPublishTarget.Kubernetes;
if (kubernetes)
{
    builder.AddCareBridgeKubernetesEnvironment();
}

// ------------------------------------------------------------------------------------------------
// v2 infrastructure (rewrite plan §3.2). The v2 bounded contexts reference these as they are built.
// ------------------------------------------------------------------------------------------------

// PostgreSQL 18: one server, one database per bounded context (ADR-015). Each context is added with
// builder.AddCareBridgeContext("<name>", "<api.csproj>", "<migrator.csproj>") (CareBridge.Hosting), which creates
// its database here, runs its migrator and starts its API only after the migrator has succeeded (#38).
// A container locally, an Azure PostgreSQL Flexible Server when published (#57), the cluster's server on Kubernetes.
// Azure Service Bus: the emulator locally, a real namespace when deployed (ADR-016, ADR-017), the cluster's namespace
// (the emulator, on kind) on Kubernetes. Topics and subscriptions are declared here as the contexts that publish and
// consume them are built. The emulator image is the one Aspire pins (servicebus-emulator 2.0.1); its SQL Server's is
// pinned too.
// Mailpit: local SMTP server with a web inbox, for notification e-mails (#80). Azure Communication Services in Azure,
// the cluster's SMTP server on Kubernetes.
ICareBridgeDatabaseServer postgres;
ICareBridgeMessageBroker messaging;
IResourceBuilder<IResourceWithConnectionString> mailpit;
IResourceBuilder<AzurePostgresFlexibleServerResource>? azurePostgres = null;
IResourceBuilder<AzureServiceBusResource>? serviceBus = null;
if (kubernetes)
{
    postgres = builder.AddCareBridgeExternalPostgres();
    messaging = builder.AddCareBridgeExternalMessageBroker();
    mailpit = builder.AddConnectionString("mailpit");
}
else
{
    azurePostgres = builder.AddCareBridgePostgres(options.PersistData);
    serviceBus = builder.AddAzureServiceBus("messaging")
        .RunAsEmulator(emulator => emulator
            // The emulator stores its state in SQL Server; on arm64 that has to be Azure SQL Edge (SqlServerImageExtensions).
            .WithSqlServer(sql => sql.WithPlatformCompatibleImage(options.UseAzureSqlEdge)))
        // An emulator that is not healthy 3 minutes after its container started is restarted, once (#276).
        .WithEmulatorRestartWhenStuck(options.ServiceBusEmulatorRestartAfter);
    mailpit = builder.AddMailPit("mailpit");
    postgres = new CareBridgeFlexibleServer(azurePostgres);
    messaging = new CareBridgeServiceBus(serviceBus);
}

// v2 React SPA (src/Frontend, #51) on the Vite dev server, with the pnpm version pinned in its package.json. The
// installer resource ("web-installer") runs `pnpm install --frozen-lockfile` first, so it never rewrites the lockfile.
// The BFF (#49, ADR-018) serves the SPA from its own origin: this dev server behind the BFF in run mode (open
// AppHost:BffUrl, https://localhost:7100), and the `pnpm build` output inside the BFF's image when published. The
// Kubernetes chart only names the images, so there the BFF's image is built with the SPA beforehand
// (scripts/ci/container-images.sh) and "web" is not in the model.
IResourceBuilder<ViteAppResource>? web = null;
if (options.IncludeWeb && !kubernetes)
{
    web = builder.AddViteApp("web", "../../Frontend")
        .WithPnpm(install: true, installArgs: ["--frozen-lockfile"]);
}

// BFF (#49, ADR-018 §1): OIDC session with the identity provider below and YARP to the context APIs (each context adds
// bff.WithContextRoute(context.Api)). Its sessions and Data Protection keys live in its own database, "bff-db", migrated
// by "bff-migrator".
var bffResources = builder.AddCareBridgeBff(
    "../../Bff/CareBridge.Bff/CareBridge.Bff.csproj",
    "../../Bff/CareBridge.Bff.Migrator/CareBridge.Bff.Migrator.csproj",
    options.BffUrl,
    postgres);
var bff = bffResources.Bff;

// Identity provider (ADR-018 §2): Keycloak in run mode, Microsoft Entra External ID when published. The BFF signs in
// with it, and every v2 context trusts it through .WithCareBridgeIdentity(identity) on AddCareBridgeContext (#50, #203):
// the authority, the context's audience and the BFF as the only authorized party. Without them a context does not start.
ICareBridgeIdentityProvider identity;
CareBridgeIdentityResources? keycloak = null;
IResourceBuilder<AzureKeyVaultResource>? keyVault = null;
if (builder.ExecutionContext.IsRunMode)
{
    // Keycloak (#48) imports infra/keycloak/carebridge-realm.json on every start: the realm roles, the BFF client, one
    // audience per context (carebridge-<context>), the four demo personas, the device simulator's client (#73) and the
    // synthetic data generator's (#99). The persona passwords, the BFF's and the machine clients' secrets and the admin
    // password are generated secret parameters. AppHost:BffUrl sets the BFF client's redirect URIs.
    keycloak = builder.AddCareBridgeKeycloak("../../../infra/keycloak/carebridge-realm.json", options.BffUrl);
    bff.WithKeycloak(keycloak);
    if (web is not null)
    {
        bff.WithSpaDevServer(web);
    }

    // The landing page's one-click sign-in as a persona (#100): the BFF gets the persona passwords and fills in
    // Keycloak's login form itself. On by default for a local run; --AppHost:DemoSignIn=false leaves only the login form.
    if (options.DemoSignIn)
    {
        bff.WithDemoSignIn(keycloak);
    }

    identity = keycloak;
}
else if (kubernetes)
{
    // The CareBridge realm on the cluster's Keycloak (#116): its authority and the BFF's client secret are values of the
    // chart. The demo sign-in needs the Development environment, so a published BFF never has it.
    var clusterKeycloak = builder.AddCareBridgeExternalKeycloak();
    bff.WithExternalKeycloak(clusterKeycloak);
    identity = clusterKeycloak;
}
else
{
    // Entra External ID (#60, #203), set up by infra/entra/setup-entra.ps1, which prints every value as a non-secret
    // parameter: the tenant's authority and ID and the BFF's client ID (shared by the BFF and the contexts), and one
    // client ID per context API ("<context>-api-client-id", added by WithCareBridgeIdentity). The BFF's client secret is
    // a Key Vault reference that infra/entra writes, and its Data Protection key ring is wrapped with a Key Vault key
    // (docs/architecture/identity.md).
    keyVault = builder.AddCareBridgeKeyVault();
    var dataProtectionKey = builder.AddBffDataProtectionKey(keyVault);
    var entra = builder.AddCareBridgeEntraExternalId();
    bff.WithEntraExternalId(entra, keyVault, dataProtectionKey);
    if (web is not null)
    {
        // The `pnpm build` output goes into the BFF's image, which serves it as static files from wwwroot.
        bff.PublishWithContainerFiles(web, "./wwwroot");
    }

    identity = entra;
}

// ------------------------------------------------------------------------------------------------
// v2 bounded contexts (rewrite plan §3.1). Each one: its database on the shared server, its migrator run to completion,
// its API, its messaging and identity, and its BFF route /api/<name>/... (ADR-018).
// ------------------------------------------------------------------------------------------------

// Care Management (M3): cases and care plans. "care-management-db", "care-management-migrator", "care-management".
// Its integration events (#65): one topic per event version, one subscription per consuming context (messaging.md §5).
// Audit subscribes to every event, which also gives each topic the subscription the emulator requires, and so does
// insights (#86), which projects every event into its dashboards and timelines; the other planned consumers
// (event-contract-policy.md §7) add theirs as they are built. Care Management consumes coordination's task and
// appointment completions, whose topics exist before coordination publishes to them (contracts-first, #77 and #78).
// Monitoring raises a missed-milestone alert from milestone-missed (#71): care-management's scheduler decides when a
// milestone is missed, and monitoring runs no scheduler of its own.
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.CaseOpened>("audit", "insights");
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.CaseStatusChanged>("audit", "insights");
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.CarePlanActivated>("audit", "insights");
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.MilestoneCompleted>("audit", "insights");
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.MilestoneSkipped>("audit", "insights");
messaging.AddCareBridgeIntegrationEvent<CareManagement.Contracts.MilestoneMissed>("monitoring", "audit", "insights");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.TaskCompleted>("care-management", "audit", "insights");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.AppointmentCompleted>("care-management", "audit", "insights");

var careManagement = builder.AddCareBridgeContext(
        "care-management",
        apiProjectPath: "../../Contexts/CareManagement/CareManagement.Api/CareManagement.Api.csproj",
        migratorProjectPath: "../../Contexts/CareManagement/CareManagement.Migrator/CareManagement.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-care-management; in Azure, parameter care-management-api-client-id

bff.WithContextRoute(careManagement.Api);

// Monitoring (M4): observation ingestion (#69), the rules engine (#70), alerts (#72) and missed-milestone alerts from
// care-management's milestone-missed (#71, subscribed above). "monitoring-db", "monitoring-migrator", "monitoring".
// observation-recorded carries no reading, so only audit and insights (the case timeline) subscribe for now.
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.ObservationRecorded>("audit", "insights");

// The alert lifecycle (#72). Coordination turns every raised alert into a follow-up task (#77); notifications (#80)
// subscribes to raised and escalated alerts; the BFF pushes every change to the SPA (#81, below); insights (#86) counts
// and charts them.
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertRaised>("audit", "coordination", "notifications", "bff", "insights");
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertAcknowledged>("audit", "bff", "insights");
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertResolved>("audit", "bff", "insights");
messaging.AddCareBridgeIntegrationEvent<Monitoring.Contracts.AlertEscalated>("notifications", "audit", "bff", "insights");

var monitoring = builder.AddCareBridgeContext(
        "monitoring",
        apiProjectPath: "../../Contexts/Monitoring/Monitoring.Api/Monitoring.Api.csproj",
        migratorProjectPath: "../../Contexts/Monitoring/Monitoring.Migrator/Monitoring.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-monitoring; in Azure, parameter monitoring-api-client-id

bff.WithContextRoute(monitoring.Api);

// Coordination (M5): care tasks (#77), created from monitoring's alert-raised (subscribed above) and by coordinators, with
// SLA due dates and assignment. "coordination-db", "coordination-migrator", "coordination". task-completed is declared
// with care-management's subscription above; audit subscribes to the rest, and the BFF to created, assigned and
// status-changed for real-time push (#81).
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.TaskCreated>("audit", "bff", "insights");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.TaskAssigned>("audit", "bff", "insights");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.TaskStatusChanged>("audit", "bff", "insights");

// Appointments (#78): appointment-completed is declared with care-management's subscription above; audit subscribes to
// the booking, the lifecycle moves and the missed appointments, and notifications to the missed ones, which it tells the
// case's coordinator about (#269).
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.AppointmentBooked>("audit", "insights");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.AppointmentStatusChanged>("audit", "insights");
messaging.AddCareBridgeIntegrationEvent<Coordination.Contracts.AppointmentMissed>("audit", "notifications", "insights");

var coordination = builder.AddCareBridgeContext(
        "coordination",
        apiProjectPath: "../../Contexts/Coordination/Coordination.Api/Coordination.Api.csproj",
        migratorProjectPath: "../../Contexts/Coordination/Coordination.Migrator/Coordination.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-coordination; in Azure, parameter coordination-api-client-id

bff.WithContextRoute(coordination.Api);

// Notifications (M5, #80): routing rules, templates, the in-app inbox and e-mail, from monitoring's alert-raised and
// alert-escalated and coordination's appointment-missed (#269), all subscribed above. "notifications-db", "notifications-migrator", "notifications". E-mail goes to
// Mailpit in run mode and through Azure Communication Services with the API's managed identity when published. Its
// links point to the SPA, which the BFF serves. The BFF pushes notification-sent (in-app) to its recipient (#81).
messaging.AddCareBridgeIntegrationEvent<Notifications.Contracts.NotificationSent>("audit", "bff", "insights");

var notifications = builder.AddCareBridgeContext(
        "notifications",
        apiProjectPath: "../../Contexts/Notifications/Notifications.Api/Notifications.Api.csproj",
        migratorProjectPath: "../../Contexts/Notifications/Notifications.Migrator/Notifications.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-notifications; in Azure, parameter notifications-api-client-id

notifications.Api.WithNotificationsEmail(mailpit, bff, options.BffUrl);
bff.WithContextRoute(notifications.Api);

// Audit (M6, #84): the tamper-evident audit log of every integration event, read from the "audit" subscription of every
// topic above. "audit-db", "audit-migrator", "audit". Append-only: in run mode the API connects as a login that can only
// read and insert audit records (WithAppendOnlyRuntimeLogin, docs/architecture/audit-log.md); a SHA-256 hash chain
// detects any other change. It publishes nothing; it also records the BFF's access events (#85, below).
var audit = builder.AddCareBridgeContext(
        "audit",
        apiProjectPath: "../../Contexts/Audit/Audit.Api/Audit.Api.csproj",
        migratorProjectPath: "../../Contexts/Audit/Audit.Migrator/Audit.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity)   // audience carebridge-audit; in Azure, parameter audit-api-client-id
    .WithAppendOnlyRuntimeLogin(postgres);

bff.WithContextRoute(audit.Api);

// Insights (M6, #86): the read side. It consumes every event above through its own subscription "insights", keeps each
// one in an append-only event archive and projects it, in the same transaction, into PostgreSQL read models: the
// dashboard, the case timeline, alerts per day, task SLA and workload. "insights-db", "insights-migrator", "insights".
// It never reads another context's database and calls no other service. The migrator rebuilds the projections from the
// archive when the projection version changes, or when started with --rebuild-projections (src/Contexts/Insights).
var insights = builder.AddCareBridgeContext(
        "insights",
        apiProjectPath: "../../Contexts/Insights/Insights.Api/Insights.Api.csproj",
        migratorProjectPath: "../../Contexts/Insights/Insights.Migrator/Insights.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging)
    .WithCareBridgeIdentity(identity);   // audience carebridge-insights; in Azure, parameter insights-api-client-id

bff.WithContextRoute(insights.Api);

// Real-time push (#81, ADR-020): the BFF reads its own subscription "bff" on the alert, task and notification topics
// above (Data Receiver) and pushes PHI-free ids to the SPA over its SignalR hub, /bff/hubs/live. Self-hosted, so the BFF
// runs as one replica in Azure.
bff.WithLiveUpdates(messaging);

// Access auditing (M6, #85): the BFF publishes the audit context's patient-record-accessed for case-scoped reads (once per
// user and case per 5 minutes), and only audit subscribes. Data Sender for the BFF (docs/architecture/audit-log.md §7).
messaging.AddCareBridgeIntegrationEvent<Audit.Contracts.PatientRecordAccessed>("audit");
bff.WithAccessAuditing(messaging);

// Device simulator (#73, tools/DeviceSimulator), run mode only: live readings for the demo caseload
// (docs/developer/demo-data.md), posted to monitoring's batch API directly with the realm's carebridge-device-simulator
// client (client credentials, role Observations.Ingest), which monitoring trusts besides the BFF. Opt-in: it waits in
// the dashboard for its Start button unless AppHost:StartDeviceSimulator is true.
if (keycloak is not null)
{
    builder.AddDeviceSimulator(monitoring, keycloak, options.StartDeviceSimulator);
}

// Synthetic data generator and demo reset (#99, tools/SyntheticData, docs/developer/demo-data.md): empties the demo data of
// every context database and populates the deterministic synthetic caseload (about 60 cases, 30 days of history) through
// the care-management, monitoring and coordination APIs, with its own client credentials identity, which those three
// trust besides the BFF. It records each run in the BFF's database for GET /bff/demo/status. Manual only: in run mode its
// "Reset demo data" command (or Start button) runs it, unless AppHost:GenerateDemoData starts it with the AppHost; in
// Azure it is a Container Apps job with a manual trigger (docs/deployment/azure.md, "Demo reset"). Not in the Kubernetes
// chart: a Deployment would run it again every time it exits.
var contexts = new Dictionary<string, CareBridgeContextResources>(StringComparer.Ordinal)
{
    ["care-management"] = careManagement,
    ["monitoring"] = monitoring,
    ["coordination"] = coordination,
    ["notifications"] = notifications,
    ["audit"] = audit,
    ["insights"] = insights,
};
if (!kubernetes)
{
    builder.AddDemoReset(contexts, bffResources.Database, identity, keyVault, options.GenerateDemoData);
}

// Connection budget (#272): every pool on the shared PostgreSQL server gets a Maximum Pool Size in its connection string
// (CareBridgePostgresConnectionBudget), in run mode as in Azure. Last, so that no later callback replaces a capped
// connection string (the audit API's runtime login above is capped too).
builder.ApplyPostgresPoolCaps();

// ------------------------------------------------------------------------------------------------
// Azure landing zone (ADR-017, #57). Only `aspire publish` and `aspire deploy` see this block; `aspire run` is
// unchanged. The generated Bicep for the dev environment is committed in infra/azure (docs/deployment/azure.md).
// ------------------------------------------------------------------------------------------------

// Local-only resources never go to Azure: Mailpit. Keycloak is not even in the publish model (Entra External ID replaces
// it in Azure, ADR-018). The v2 SPA ("web") stays in the model because the BFF consumes it (PublishWithContainerFiles
// above): Aspire builds it only to copy its output into the BFF's image and deploys no app for it.
if (azurePostgres is not null && serviceBus is not null)
{
    builder.ExcludeFromAzure(resource => resource.Name is "mailpit");

    builder.AddCareBridgeAzureLandingZone(azurePostgres, serviceBus);
}

builder.Build().Run();
