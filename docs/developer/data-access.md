# Data Access

**Document type:** Developer guide
**Last updated:** 2026-12-02

This guide describes how a v2 bounded context stores its data: PostgreSQL 18 with one database per context,
EF Core 11 with the CareBridge conventions, a migration worker that runs before the context's API starts, EF Core
migration bundles for cloud jobs, and a seed hook. It implements [#38](https://github.com/artemsemdev/CareBridge/issues/38)
and follows [ADR-015](../decisions/015-technology-stack-and-version-policy.md) (EF Core 11, Npgsql 11, PostgreSQL 18),
[ADR-016](../decisions/016-messaging-wolverine-outbox.md) (Wolverine outbox, #39) and
[ADR-017](../decisions/017-azure-container-apps-hosting.md) (migration bundles as Container Apps jobs).

---

## 1. The pieces

| Piece | Where | What it does |
|---|---|---|
| `CareBridge.BuildingBlocks.Data` | `src/BuildingBlocks/CareBridge.BuildingBlocks.Data/` | `AddCareBridgeDbContext<T>()`, the model conventions, the audit interceptor, the migration worker, `ISeeder<T>` and the design-time factory base class |
| `CareBridge.Hosting` | `src/AppHost/CareBridge.Hosting/` | AppHost helpers: `AddCareBridgePostgres()` and `AddCareBridgeContext()` |
| `<Context>.Migrator` | `src/Contexts/<Context>/<Context>.Migrator/`, one per context | A few lines of `Program.cs` that host the migration worker |
| `scripts/build-migration-bundles.sh` | `scripts/` | Builds one `efbundle` executable per context into `artifacts/bundles/` |
| `dotnet-ef` | `.config/dotnet-tools.json` | The EF Core CLI as a local tool: `dotnet tool restore`, then `dotnet ef ...` |
| Data sample | `tests/Data.Sample/` | A test-only context that proves all of the above (section 9) |

```mermaid
flowchart LR
    subgraph apphost["AppHost (AddCareBridgeContext)"]
        pg[("postgres<br/>PostgreSQL 18")] --> db[("&lt;name&gt;-db")]
        db --> mig["&lt;name&gt;-migrator<br/>migrate + seed, exit 0"]
        mig -->|WaitForCompletion| api["&lt;name&gt;<br/>context API"]
        db --> api
    end
    subgraph cloud["Azure (#59)"]
        job["Container Apps job<br/>&lt;Context&gt;.efbundle"] --> azpg[("Flexible Server<br/>database per context")]
    end
```

## 2. Registering a context's DbContext

In the context's API (and in its migrator), register the `DbContext` with the connection name of its database
resource:

```csharp
builder.AddServiceDefaults();
builder.AddCareBridgeDbContext<CareManagementDbContext>("care-management-db");
```

`AddCareBridgeDbContext<T>(connectionName)`:

1. Reads `ConnectionStrings:{connectionName}`. Aspire injects it from the AppHost; it also injects a portable alias
   (`care_management_db`), which is tried second.
2. Registers the context with `AddDbContext` (scoped, not pooled) and configures it with
   `UseCareBridgeNpgsql(connectionString)` (Npgsql, PostgreSQL 18, snake_case names) and the
   `AuditingSaveChangesInterceptor`. A scoped registration lets the interceptor use scoped services such as the
   signed-in user.
3. Calls the Aspire Npgsql EF Core integration's `EnrichNpgsqlDbContext<T>()`, which adds connection retries
   (`NpgsqlRetryingExecutionStrategy`), a `DbContext` health check (part of `/health/ready`), logging, and
   OpenTelemetry traces and metrics for every command. Tune them with the optional `configureSettings` argument or
   the `Aspire:Npgsql:EntityFrameworkCore:PostgreSQL` configuration section.

Extra EF Core options go in the optional `configureDbContextOptions` argument. Registering through Aspire's
`AddNpgsqlDbContext` instead is not used, because it registers a pooled context, which cannot take scoped
dependencies.

> Because retries are on, code that opens its own transaction must run inside
> `context.Database.CreateExecutionStrategy().ExecuteAsync(...)`. A plain `SaveChangesAsync` needs nothing.

## 3. Conventions

| Convention | How | Result |
|---|---|---|
| snake_case names | `EFCore.NamingConventions` (`UseSnakeCaseNamingConvention`), in `UseCareBridgeNpgsql` | `SampleItems` → table `sample_items`, `DueAt` → `due_at`, keys `pk_sample_items`, indexes `ix_sample_items_status` |
| Enums as strings | `ApplyCareBridgeConventions()` | Enum properties, nullable ones included, are stored as their names in `text` columns |
| UTC `DateTimeOffset` | `ApplyCareBridgeConventions()` (`UtcDateTimeOffsetConverter`) | Stored in `timestamptz`; values and query parameters with any offset are converted to UTC first (Npgsql alone rejects a non-zero offset); values read back have offset zero |
| Optimistic concurrency | `ApplyCareBridgeConventions()` | Every table-mapped root entity gets a `uint` shadow property `RowVersion` mapped to the PostgreSQL system column `xmin` (type `xid`). Updates and deletes check it; a conflict throws `DbUpdateConcurrencyException`. The migration creates no column for it. |
| Audit columns | `ApplyCareBridgeConventions()` + `AuditingSaveChangesInterceptor` | `created_at`, `updated_at` (`timestamptz`, required) and `created_by`, `updated_by` (`varchar(256)`, optional) on every table-mapped root entity, set on save from `TimeProvider` and `IAuditActorAccessor` |

### Base class or extension?

The model conventions are a **`ModelBuilder` extension**, not a base `DbContext`. A context keeps its own base class
(Wolverine's EF Core integration in #39 configures the context too) and opts in with one line, last in
`OnModelCreating`:

```csharp
public sealed class CareManagementDbContext(DbContextOptions<CareManagementDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CareManagementDbContext).Assembly);

        // Last, so that the conventions see every entity and property configured above.
        modelBuilder.ApplyCareBridgeConventions();
    }
}
```

snake_case naming is an options-level convention, so it lives in `UseCareBridgeNpgsql`, which both
`AddCareBridgeDbContext` and the design-time factory call.

Details:

- **Domain classes stay persistence-free.** `RowVersion` and the audit columns are shadow properties; a Domain class
  does not need a base class, an interface or an attribute (`tests/Architecture.Tests` keeps EF Core out of
  `*.Domain`). If an entity declares a property with an audit name, for example `CreatedAt`, it is used as the audit
  column, but it must have the audit type, and the interceptor owns its value.
- **Reading the shadow values:** `context.Entry(entity).Property<uint>(ConcurrencyToken.PropertyName)` (for an ETag,
  for example) or `EF.Property<DateTimeOffset>(entity, AuditColumns.CreatedAt)` in a query.
- **Who is acting:** register a scoped `IAuditActorAccessor` (the API building block, #41, will supply one from the
  user's claims). Without one, `created_by` and `updated_by` stay `null`.
- **Creation values never change.** On update the interceptor sets `updated_at` and `updated_by` and marks
  `created_at` and `created_by` as unmodified, so they cannot be overwritten.
- **Opting out:** `modelBuilder.Entity<T>().ExcludeFromCareBridgeConventions()` (before `ApplyCareBridgeConventions`)
  skips an entity entirely, for tables whose schema another library owns, such as Wolverine's envelope tables (#39).
  Entities that already have a concurrency token keep theirs, and properties that already have a value converter are
  left alone.
- **Use `DateTimeOffset`** for instants. `DateTime` is not converted.

## 4. Adding migrations

Each context has a design-time factory, so `dotnet ef` builds the model without a host, configuration or
database:

```csharp
public sealed class CareManagementDesignTimeDbContextFactory : CareBridgeDesignTimeDbContextFactory<CareManagementDbContext>
{
    protected override CareManagementDbContext CreateDbContext(DbContextOptions<CareManagementDbContext> options) => new(options);
}
```

The project that holds the `DbContext` and its migrations also references `Microsoft.EntityFrameworkCore.Design`
with `PrivateAssets="all"`. Then, from the repository root:

```bash
dotnet tool restore                                   # once per clone: installs dotnet-ef 11.0.0 (local tool)

# Add a migration (the project is its own startup project)
dotnet ef migrations add AddDueDate \
  --project src/Contexts/CareManagement/CareManagement.Api \
  --startup-project src/Contexts/CareManagement/CareManagement.Api

# Check that the model and the snapshot agree (exit code 0, "No changes have been made to the model")
dotnet ef migrations has-pending-model-changes \
  --project src/Contexts/CareManagement/CareManagement.Api \
  --startup-project src/Contexts/CareManagement/CareManagement.Api

# Show the SQL of all migrations
dotnet ef migrations script --idempotent \
  --project src/Contexts/CareManagement/CareManagement.Api \
  --startup-project src/Contexts/CareManagement/CareManagement.Api

# Remove the last, unapplied migration
dotnet ef migrations remove \
  --project src/Contexts/CareManagement/CareManagement.Api \
  --startup-project src/Contexts/CareManagement/CareManagement.Api
```

For the data sample, replace the path with `tests/Data.Sample/Data.Sample.Persistence`.

Every migration needs the **migration test** of the [test strategy](../testing/test-strategy.md) (layer 5): all
migrations apply to an empty PostgreSQL 18 database, applying them again is a no-op, and
`context.Database.HasPendingModelChanges()` is `false`. `tests/BuildingBlocks.Data.Tests/MigrationTests.cs` is the
template to copy.

## 5. The migration worker

Each context has a small migrator console project that hosts the block's `MigrationWorker<TContext>`. Its whole
`Program.cs`:

```csharp
using CareBridge.BuildingBlocks.Data;
using CareBridge.BuildingBlocks.Data.Migrations;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();                                            // telemetry to the Aspire dashboard
builder.AddCareBridgeDbContext<CareManagementDbContext>("care-management-db");
builder.AddMigrationWorker<CareManagementDbContext>()
    .AddSeeder<CareManagementSeeder>();                                  // optional

return await builder.Build().RunMigrationWorkerAsync();
```

The worker:

1. Applies the pending migrations with `Database.MigrateAsync()`. EF Core holds a database lock while it migrates,
   so two workers cannot apply the same migration twice.
2. Runs the migration steps registered with `AddMigrationStep<TStep>()` in registration order, for schema work that
   EF Core migrations do not cover, such as Wolverine's message store (section 11).
3. Runs the seeders (section 7) in registration order, each inside the execution strategy.
4. Stops the host. `RunMigrationWorkerAsync()` returns **0** when everything succeeded and **1** on any failure
   (an unreachable database, a failing migration or seeder, or a cancelled run); `Program.cs` returns it as the
   process exit code.

Telemetry: the worker records a `migrate <Context>` span with a `migrate-step <Context>` child span per step and a
`seed <Context>` child span per seeder, on the
`CareBridge.BuildingBlocks.Data.Migrations` activity source, which `AddMigrationWorker` registers with
OpenTelemetry. The Npgsql command spans from the Aspire integration nest under them. `AddServiceDefaults()` exports
everything to the dashboard (`aspire otel spans <name>-migrator`).

The migrator replaces the legacy `tools/db-migrator`, which applied the EF Core migrations of the v0.6 services; that
tool was deleted at the coordination cutover (#83), with the last SQL-backed legacy services.

## 6. The AppHost: one line per context

`src/AppHost/CareBridge.Hosting` is a plain library (not an AppHost) shared by `src/AppHost/CareBridge.AppHost` and
test AppHosts such as `tests/Data.Sample/Data.Sample.AppHost`. The real AppHost adds the shared server with
`builder.AddCareBridgePostgres(persistData)` and each context with the call below. The server is declared as an Azure
Database for PostgreSQL Flexible Server that runs as the `postgres:18` container locally (`RunAsContainer`): `aspire run`
and the test AppHosts get the container, and `aspire publish` emits the Flexible Server with one database per context
([Azure landing zone](../deployment/azure.md)). The context's database resource is therefore an
`AzurePostgresFlexibleServerDatabaseResource`; its connection name and local connection string are unchanged.

```csharp
builder.AddCareBridgeContext(
    "care-management",
    apiProjectPath: "../../Contexts/CareManagement/CareManagement.Api/CareManagement.Api.csproj",
    migratorProjectPath: "../../Contexts/CareManagement/CareManagement.Migrator/CareManagement.Migrator.csproj");
```

| Resource | Name | Wiring |
|---|---|---|
| Database | `care-management-db` (PostgreSQL database `care_management`) | `postgres.AddDatabase(...)`; Aspire creates it once the server is healthy. The resource name is the connection name. |
| Migrator | `care-management-migrator` | `WithReference(db)`, `WaitFor(db)`; runs to completion |
| API | `care-management` (also its service discovery name) | HTTP endpoint `http`, health check on `/health/ready`, `WithReference(db)`, `WaitFor(db)`, **`WaitForCompletion(migrator)`**: the API starts only after the migrator exited with code 0. If the migrator fails, the API is not started. |

A real context's migrator is `src/Contexts/<Context>/<Context>.Migrator`, and the `carebridge-context` template
generates it (#174). It references its own Api for the `DbContext` and the migrations, and no project under `src/`
may reference it; test projects may. The architecture tests check both
([solution structure](solution-structure.md), sections 2 and 5).

Launch profiles are not committed for services, so the helper excludes them; the AppHost assigns ports. The helper
returns the three resource builders (`CareBridgeContextResources`), so the caller can add more, such as a Service Bus
reference in #39.

No credential is written anywhere: the PostgreSQL password is a generated Aspire parameter, kept in the AppHost's
user secrets, and connection strings are injected as environment variables.

## 7. Seeding

`ISeeder<TContext>` is the seed hook, for the synthetic data generator later in the program
([ADR-010](../decisions/010-synthetic-data-only.md): synthetic data only):

```csharp
public sealed class CareManagementSeeder : ISeeder<CareManagementDbContext>
{
    public async Task SeedAsync(CareManagementDbContext context, CancellationToken cancellationToken)
    {
        if (await context.Patients.AnyAsync(cancellationToken))
        {
            return;                         // idempotent: the migrator runs on every start
        }

        context.Patients.AddRange(SyntheticPatients.Create());
        await context.SaveChangesAsync(cancellationToken);
    }
}
```

- Register it with `AddMigrationWorker<T>().AddSeeder<TSeeder>()`. Seeders are scoped and run in registration order,
  after the migrations, in the migrator only. A no-op seeder (`NoOpSeeder<T>`) is always registered first, so a
  context without seed data needs no code.
- A seeder must be **idempotent**. The worker clears the change tracker before a retry.
- Seeders do **not** run in migration bundles: bundles change the schema only.

## 8. Migration bundles for cloud jobs

In Azure, each context's database is migrated by a Container Apps job before a new revision takes traffic
([ADR-017](../decisions/017-azure-container-apps-hosting.md), #59). The job runs the context's **migrator image** (the
migration worker, `PublishAsMigrationJob` in `CareBridge.Hosting`), not a bare bundle, because the migrator also
creates the Wolverine tables ([messaging](messaging.md)); the deploy workflow starts each job and waits for it
([deploy workflow](../deployment/ci-cd.md#deploy-workflow)). The bundles stay a build check (CI job
`migration-bundles`) and a way to migrate by hand. `scripts/build-migration-bundles.sh` builds them:

```bash
scripts/build-migration-bundles.sh                         # every project under src/Contexts with EF migrations
scripts/build-migration-bundles.sh tests/Data.Sample/Data.Sample.Persistence   # the given project(s)
BUNDLE_RUNTIME=linux-x64 scripts/build-migration-bundles.sh                     # self-contained, for the job image
```

- Contexts are found from their model snapshots (`*ModelSnapshot.cs`); a project with two contexts yields two
  bundles. With no contexts, the script says so and exits 0.
- Output: `artifacts/bundles/<Context>.efbundle` (gitignored). `BUNDLE_OUTPUT_DIR` and `BUNDLE_CONFIGURATION`
  (default `Release`) override the defaults.
- Without `BUNDLE_RUNTIME` the bundle is framework-dependent for the current machine. If it cannot find the .NET 11
  runtime, set `DOTNET_ROOT` (for example `DOTNET_ROOT=$HOME/.dotnet`).

Run a bundle with the target database's connection string; a second run is a no-op:

```bash
artifacts/bundles/SampleDbContext.efbundle --connection "$CONNECTION_STRING"
# Applying migration '20261202030557_InitialCreate'.
# ...
# No migrations were applied. The database is already up to date.
```

In Azure the job authenticates to PostgreSQL with its managed identity (Microsoft Entra authentication, no
password, ADR-017). A connection string without a password (what Aspire publishes for the Flexible Server: `Host=...;
Database=...`) switches the data block to Entra authentication: `CareBridgeNpgsqlAuthentication` forces
`SSL Mode=Require`, takes the user name from the identity's token and fetches a fresh access token as the password for every new physical connection. See
[Identity and access](../architecture/identity.md). A bare bundle run by hand takes a connection string with a
password or a token you fetched yourself.

## 9. The data sample and the tests

No bounded context exists yet, so a test-only sample proves the block end to end. It lives under `tests/`, outside
`src/Contexts`, so the architecture tests never treat it as a context.

| Project | Role |
|---|---|
| `tests/Data.Sample/Data.Sample.Persistence` | `SampleDbContext` (table `sample_items`), `SampleItem`, `SampleSeeder`, the design-time factory and a real `InitialCreate` migration |
| `tests/Data.Sample/Data.Sample.Migrator` | The migrator, exactly as in section 5 |
| `tests/Data.Sample/Data.Sample.Api` | Minimal API: `GET /sample-items` reads the migrated, seeded table |
| `tests/Data.Sample/Data.Sample.AppHost` | `AddCareBridgePostgres()` + `AddCareBridgeContext("data-sample", ...)` |
| `tests/BuildingBlocks.Data.Tests` | The tests below |

| Test class | Docker | Checks |
|---|---|---|
| `ConventionModelTests` | no | snake_case names, enums as text, UTC converter, `xmin`, audit column shape, opt-out |
| `MigrationTests` | yes (`postgres:18`) | Migrations apply to an empty database; re-applying is a no-op; no pending model changes |
| `ConventionIntegrationTests` | yes | Column names in the database, enum names stored, UTC storage and query parameters, `xmin` conflict throws `DbUpdateConcurrencyException`, audit columns from a `FakeTimeProvider` and actor |
| `MigrationWorkerTests` | yes | Exit code 0 and seeded data, second run unchanged, exit code 1 when the database is unreachable or a seeder fails, `migrate` and `seed` spans |
| `SampleAppHostTests` | yes (Aspire) | The migrator finishes with exit code 0 before the API runs; the API returns the seeded rows |

Docker-dependent tests carry `[Trait("Category", "Integration")]`:

```bash
dotnet test tests/BuildingBlocks.Data.Tests                                  # all
dotnet test tests/BuildingBlocks.Data.Tests --filter "Category!=Integration" # without Docker
```

The tests use Testcontainers directly; the shared PostgreSQL fixture of the testing building block (#43) can replace
`PostgreSqlFixture` later.

To run the sample by hand with the Aspire CLI:

```bash
aspire run --apphost tests/Data.Sample/Data.Sample.AppHost/Data.Sample.AppHost.csproj
```

The dashboard shows `data-sample` in `Waiting` until `data-sample-migrator` is `Finished (exit code: 0)`.

## 10. Packages

| Package | Version | Note |
|---|---|---|
| `Aspire.Npgsql.EntityFrameworkCore.PostgreSQL` | 17.0.0-preview.1.26567.5 | The only Aspire 17 build of the client integration is a preview. It was built against Npgsql EF Core 11.0.0-rc.3. |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | 11.0.0 | Referenced directly to lift the preview's release-candidate dependency to GA |
| `Npgsql.OpenTelemetry` | 11.0.0 | Same reason |
| `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` | 11.0.0 | Same reason |
| `EFCore.NamingConventions` | 11.0.0 | snake_case naming |
| `dotnet-ef` (local tool) | 11.0.0 | `.config/dotnet-tools.json` |
| `Testcontainers.PostgreSql` | 4.17.0 | Tests |
| `Microsoft.Extensions.TimeProvider.Testing` | 11.0.1 | Tests (`FakeTimeProvider`) |

`Npgsql.DependencyInjection` stays at 10.0.3 through the Aspire preview: no 11.x exists. Move to the GA client
integration once Aspire ships it.

## 11. The outbox and inbox tables (#39)

The messaging building block maps Wolverine's envelope tables into each context's `DbContext` with
`MapCareBridgeMessageStorage()`, which keeps them out of the CareBridge conventions and out of EF Core migrations.
The migration worker creates them through its step hook (`AddMigrationStep<TStep>()`; the messaging block's
`AddMessageStore()`), after the EF Core migrations and before the seeders. EF Core migration bundles do not create them.
See [messaging.md](messaging.md#6-storage-outbox-and-inbox).
