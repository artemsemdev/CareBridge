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
    // Entra External ID replaces Keycloak in Azure (ADR-018 §2, #60): the client secret is a Key Vault reference that
    // infra/entra writes, and the Data Protection key ring is wrapped with a Key Vault key (docs/architecture/identity.md).
    var keyVault = builder.AddCareBridgeKeyVault();
    bff.WithEntraExternalId(keyVault, builder.AddBffDataProtectionKey(keyVault));
    if (web is not null)
    {
        // The `pnpm build` output goes into the BFF's image, which serves it as static files from wwwroot.
        bff.PublishWithContainerFiles(web, "./wwwroot");
    }
}

// ------------------------------------------------------------------------------------------------
// v2 bounded contexts (rewrite plan §3.1). Each one: its database on the shared server, its migrator run to completion,
// its API, its messaging and identity, and its BFF route /api/<name>/... (ADR-018).
// ------------------------------------------------------------------------------------------------

// Care Management (M3): cases and care plans. "care-management-db", "care-management-migrator", "care-management".
// It publishes no integration events yet (#65), so it declares no topic; its Wolverine host still runs with the outbox.
var careManagement = builder.AddCareBridgeContext(
        "care-management",
        apiProjectPath: "../../Contexts/CareManagement/CareManagement.Api/CareManagement.Api.csproj",
        migratorProjectPath: "../../Contexts/CareManagement/CareManagement.Migrator/CareManagement.Migrator.csproj",
        postgres)
    .WithCareBridgeMessaging(messaging);
if (builder.ExecutionContext.IsRunMode)
{
    // Keycloak runs locally only. In Azure the context APIs validate Entra External ID tokens, which the security
    // building block takes on in M3 (docs/architecture/identity.md, "Open items").
    careManagement.WithCareBridgeIdentity(identity);   // audience carebridge-care-management
}

bff.WithContextRoute(careManagement.Api);

// ------------------------------------------------------------------------------------------------
// Legacy v0.6 stack (ADR-013 strangler fig). Kept running until the legacy cutover, then deleted.
// Ports, connection-string names and configuration keys match the v0.6 services unchanged.
// ------------------------------------------------------------------------------------------------

// Without it (AppHost:IncludeLegacy=false) the BFF has no legacy routes (the legacy API paths answer 404 and /legacy/
// is the v2 SPA's 404 page): the end-to-end smoke tests (tests/e2e, #56) start the v2 stack only.
if (options.IncludeLegacy)
{
    builder.AddLegacyStack(options, bff);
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
