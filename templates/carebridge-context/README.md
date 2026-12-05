# carebridge-context template

A `dotnet new` template that scaffolds a CareBridge v2 bounded context, already wired to every platform building
block. The layout, the dependency rules and the architecture tests are described in
[docs/developer/solution-structure.md](../../docs/developer/solution-structure.md).

This README is not generated: `template.json` leaves it out.

## Use it

From the repository root:

```bash
dotnet new install ./templates/carebridge-context
dotnet new carebridge-context -n CareManagement -o .

dotnet sln CareBridge.slnx add --include-references false \
  src/Contexts/CareManagement/*/*.csproj \
  tests/CareManagement.*.Tests/*.csproj

dotnet restore CareBridge.slnx
dotnet build CareBridge.slnx
dotnet test CareBridge.slnx
```

The template ships no NuGet lock files: package versions move on, so the context's lock files are written by its
first restore. `dotnet restore CareBridge.slnx` writes a `packages.lock.json` next to each new project and updates
those of `tests/Architecture.Tests` and `tests/Contracts.Tests`, which reference every context. Commit all of them
with the context; CI restores in locked mode and fails with NU1004 without them
([CONTRIBUTING.md](../../CONTRIBUTING.md#adding-or-updating-a-nuget-package)). If you wire the context into the
AppHost (below), restore again and commit the AppHost's updated lock file too.

Always use `-o .`. The template writes to `src/Contexts/<Name>/`, `tests/` and `contracts/events/`, and its
project references are relative to those folders. `-n` is the context name in PascalCase. The template also derives
the kebab-case name from it, for example `care-management`. That name is used for messaging, the AppHost, the
database connection name (`care-management-db`) and the event type names (`carebridge.care-management.<event>`).

Uninstall it with `dotnet new uninstall ./templates/carebridge-context`.

## What the context gets

| Building block | Where in the generated context |
|---|---|
| ServiceDefaults (#37) | `Program.cs` of the Api and the Migrator: `builder.AddServiceDefaults()`. The Api also maps `/health/live` and `/health/ready` with `app.MapDefaultEndpoints()`. |
| API conventions (#41) | `AddCareBridgeApi()`, `AddValidation()`, `UseCareBridgeApi()`, `UseCareBridgeIdempotency()`, and two vertical slices under `Features/`. |
| Data (#38) | `Infrastructure/Persistence/<Name>DbContext.cs` applies `ApplyCareBridgeConventions()`, the entity configuration and the design-time factory. `Migrations/` holds the initial migration. |
| Migrator (#38) | `<Name>.Migrator` runs `RunMigrationWorkerAsync()`: migrations, `AddMessageStore()` and an optional seeder (`ExampleItemSeeder`). |
| Messaging (#39) | `Infrastructure/InfrastructureHostingExtensions.cs` calls `AddCareBridgeMessaging<<Name>DbContext>`, which also registers the DbContext. `OpenExampleItemHandler` publishes `ExampleItemOpened` (`carebridge.<name>.example-item-opened`, version 1) with `IIntegrationEventPublisher` and commits it with the item through `IUnitOfWork`, using the outbox. |
| Observability (#42) | `Infrastructure/Telemetry/<Name>Telemetry.cs` defines the `CareBridge.<Name>` ActivitySource and meter, and the `carebridge.example_items.opened` counter. ServiceDefaults exports both. |
| Container images (#58) | `<CareBridgeImageName>` in the Api and Migrator project files (`<name>` and `<name>-migrator`, the AppHost resource names): `Directory.Build.targets` turns each into a chiseled, non-root image `carebridge-<name>`, and `.github/workflows/images.yml` builds, scans and, on `master`, publishes it with no further change. See [container images](../../docs/deployment/container-images.md#how-a-context-gets-its-images). |
| Contracts (#40) | `contracts/events/carebridge.<name>.example-item-opened.v1.schema.json` and its snapshot in `tests/Contracts.Tests/Snapshots/`. With them, the contract tests pass straight away. |
| Security (#50) | `Program.cs`: `AddCareBridgeSecurity()` and `UseCareBridgeSecurity()`, so every request needs a valid token for the context's audience. `Features/FeatureRegistration.cs` gives each endpoint one permission with `RequirePermission(...)` (the template borrows `cases.read` and `cases.write`; use the permissions of the context's area in ADR-018 §4). `Infrastructure/Security/CurrentActorAuditAccessor.cs` writes the token's subject to the audit columns. See [docs/developer/security.md](../../docs/developer/security.md). |
| Testing (#43) | `<Name>.Domain.Tests` (unit), with its Stryker.NET configuration (`stryker-config.json`, #95: `scripts/ci/run-mutation.sh <Name>`, ≥ 60 % mutation score). `<Name>.Api.Tests` uses `WebApplicationFactory` on PostgreSQL with Wolverine's transports stubbed. `<Name>.Integration.Tests` runs the migrator and an outbox test against PostgreSQL and the Service Bus emulator. Docker tests are `[IntegrationFact]`. The API tests call the endpoints with real tokens from `TestTokenIssuer`, and `<Name>.Api.Tests/Security/AuthorizationMatrixTests.cs` runs the authorization matrix without Docker: completeness, every persona against every endpoint, anonymous and invalid tokens. Add a row to its matrix with every new endpoint. |

The generated context has no TODOs left.

## Wire it into the AppHost

The generated `src/Contexts/<Name>/README.md` has the snippet with the context's names filled in. For a context
named `CareManagement`, it looks like this:

```csharp
// src/AppHost/CareBridge.AppHost/AppHost.cs
// identity: already there; Keycloak in run mode, Entra External ID when published (#48, #203)
var serviceBus = builder.AddCareBridgeServiceBus(options.UseAzureSqlEdge);   // once, replacing AddAzureServiceBus(...)
serviceBus.AddCareBridgeIntegrationEvent<CareManagement.Contracts.ExampleItemOpened>("audit");   // one per consumer

builder.AddCareBridgeContext(
        "care-management",
        apiProjectPath: "../../Contexts/CareManagement/CareManagement.Api/CareManagement.Api.csproj",
        migratorProjectPath: "../../Contexts/CareManagement/CareManagement.Migrator/CareManagement.Migrator.csproj")
    .WithCareBridgeMessaging(serviceBus)
    .WithCareBridgeIdentity(identity);   // audience carebridge-care-management
```

`WithCareBridgeIdentity` passes the identity provider's authority, the context's audience and the BFF as the
authorized party: the Keycloak realm and `carebridge-<name>` in run mode, Entra External ID and the API app's client ID
(a new parameter `<name>-api-client-id`) when published. Without them the API does not start. The audience must exist
in the realm: if the context is not one of the six in ADR-018 §3, add its `carebridge-<name>` audience client to
`infra/keycloak/carebridge-realm.json` and to `CareBridgeIdentityHostingExtensions.Audiences` first. For Azure, add
`CAREBRIDGE_<NAME>_API_CLIENT_ID` (printed by `infra/entra/setup-entra.ps1`) to the required variables of
`scripts/azure/deploy.sh` and to `.github/workflows/deploy.yml`, and regenerate `infra/azure`.

The AppHost also needs a reference to the Contracts project, as a library rather than a resource
(`IsAspireProjectResource="false"`). Every topic needs at least one subscription, or the Service Bus emulator does
not start. Audit subscribes to every event, so the snippet names it.

## Change the template

The template is a working context named `SampleContext`. The template engine renames `SampleContext` to the context
name and `sample-context` to its kebab-case form, in file names and in file contents. To change the template, the
easiest way is to generate a context, change and test it, and copy the result back with the names put back. After
a model change, regenerate the initial migration from the generated context. After a contract change, export the
schema again (`CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests`) and copy both files back.

Verify the template as CI does (Docker required):

```bash
scripts/ci/verify-context-template.sh
```

The script installs the template into a private template hive. It generates `TemplateCheck` into a throwaway copy of
the repository, writes the lock files of the generated projects and checks that no other lock file changed, then
builds it with a locked restore and `-warnaserror`. It checks formatting, then runs the generated tests, the
architecture tests (no skips allowed) and the contract tests. The repository itself is never written to. See
[solution-structure.md, section 4](../../docs/developer/solution-structure.md#4-scaffolding-a-context).
