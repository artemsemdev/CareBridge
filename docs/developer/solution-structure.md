# Solution Structure

**Document type:** Developer guide
**Last updated:** 2026-12-03

This guide describes how the v2 code is laid out, which project may depend on which, how a feature is organized
inside a context, how to scaffold a new context, and which architecture tests enforce the rules. It implements
[#36](https://github.com/artemsemdev/CareBridge/issues/36) and follows [ADR-014](../decisions/014-right-sized-service-decomposition.md)
(6 bounded contexts and a BFF), [ADR-015](../decisions/015-technology-stack-and-version-policy.md) (stack and build
settings) and [ADR-019](../decisions/019-test-strategy-and-quality-gates.md) (test strategy).

---

## 1. Layout

During the strangler-fig rewrite ([ADR-013](../decisions/013-strangler-fig-rewrite.md)) the v0.6 legacy code and
the v2 code live side by side in one solution, `CareBridge.slnx`. Legacy code is removed context by context at
each cutover; v2 code never references it.

```text
CareBridge/
├── CareBridge.slnx                   One solution for legacy and v2 code
├── Directory.Build.props             net11.0, nullable, warnings as errors, latest-recommended analyzers
├── Directory.Packages.props          Central package versions
├── global.json                       SDK 11.0.100
│
├── contracts/
│   └── events/                       v2  Committed JSON Schema per integration event version (#40)
│
├── infra/
│   ├── keycloak/                     v2  carebridge-realm.json: local Keycloak realm as code (#48, ADR-018)
│   └── azure/                        v2  Bicep generated from the AppHost (#57); never edited by hand
│
├── src/
│   ├── AppHost/                      v2  Aspire AppHost (#37) and CareBridge.Hosting, its shared helpers (#38)
│   ├── ServiceDefaults/              v2  Aspire ServiceDefaults: telemetry, health, resilience (#37)
│   ├── BuildingBlocks/               v2  Shared libraries, one folder per block (see README.md there)
│   │   ├── CareBridge.BuildingBlocks.Contracts/
│   │   ├── CareBridge.BuildingBlocks.Data/   PostgreSQL + EF Core conventions, migration worker (#38)
│   │   ├── CareBridge.BuildingBlocks.Observability/   Telemetry names, metric conventions, trace context in messages (#42)
│   │   ├── CareBridge.BuildingBlocks.Security/   Zero-trust JWT validation, ADR-018 permissions, deny by default (#50)
│   │   └── CareBridge.BuildingBlocks.Testing/      Test harness, referenced by test projects only (#43)
│   ├── Contexts/                     v2  One folder per bounded context; CareManagement since M3 (#61)
│   │   └── <Context>/
│   │       ├── <Context>.Domain/
│   │       ├── <Context>.Api/
│   │       ├── <Context>.Contracts/
│   │       └── <Context>.Migrator/
│   ├── Bff/                          v2  The BFF (#49): OIDC cookie session, YARP, CSRF, SPA hosting (README.md there)
│   │   ├── CareBridge.Bff/                   The host
│   │   └── CareBridge.Bff.Migrator/          Applies the BFF's session-store migrations, then exits
│   ├── Frontend/                     v2  React SPA: pnpm, Vite, React, TypeScript, Tailwind (#51)
│   │
│   ├── gateway/                      legacy  CareBridge.Gateway, now behind the BFF (no mock user)
│   ├── services/                     legacy  2 CareBridge.*Service projects (audit, reporting); #83 deleted task, appointment and notification
│   ├── shared/                       legacy  CareBridge.Shared.Contracts, CareBridge.Shared.Infrastructure
│   └── web/                          legacy  carebridge-ui (React 18)
│
├── templates/
│   └── carebridge-context/           v2  dotnet new template for a bounded context
│
├── tests/
│   ├── <Context>.Domain.Tests/       v2  Unit and property-based tests (xUnit v3)
│   ├── <Context>.Api.Tests/          v2  Component and API tests (WebApplicationFactory)
│   ├── <Context>.Integration.Tests/  v2  PostgreSQL, messaging and migration tests (Docker, Category=Integration)
│   ├── AcceptanceCases/              v2  Acceptance-case catalogs ported from the legacy tests (JSON, #43)
│   ├── AcceptanceCases.Tests/        v2  Checks the catalogs; runs the audit ones against the legacy code until #89
│   ├── BuildingBlocks.Testing.Tests/ v2  Self-tests of the test harness (with BuildingBlocks.Testing.SampleAppHost)
│   ├── Architecture.Tests/           v2  ArchUnitNET rules (this guide, section 5)
│   ├── Architecture.Fixtures/        v2  Deliberately good and bad assemblies for the rule self-tests
│   ├── Contracts.Tests/              v2  Event schema snapshots, compatibility check and PHI guard (#40)
│   ├── Contracts.Fixtures/           v2  Breaking-change and PHI-leaking events for the contract self-tests
│   ├── BuildingBlocks.Data.Tests/    v2  Data block: migration, convention and Aspire tests (#38)
│   ├── BuildingBlocks.Observability.Tests/  v2  Trace context, metric conventions and export, legacy RabbitMQ spans (#42)
│   ├── BuildingBlocks.Security.Tests/  v2  Role matrix against ADR-018, startup validation, tokens over HTTP, matrix kit (#50)
│   ├── Data.Sample/                  v2  Test-only sample context, migrator, API and AppHost (#38)
│   ├── Identity.Integration.Tests/   v2  Keycloak realm: persona sign-in with PKCE, roles, token exchange (#48); services trust its tokens (#50)
│   ├── Bff.Tests/                    v2  BFF component tests against a fake OIDC provider and an echo API (#49)
│   ├── Bff.Integration.Tests/        v2  BFF against real Keycloak and PostgreSQL (Docker, #49)
│   ├── CareBridge.AppHost.Tests/     v2  AppHost model tests and the smoke test (#37, #49)
│   ├── DeviceSimulator.Tests/        v2  Device simulator: scenarios, run, clients; batches to the real Monitoring API (#73)
│   └── unit/                         legacy  3 xUnit v2 projects (7 with 140 tests in v0.6; #68, #76 and #83 deleted four)
│
├── scripts/
│   ├── build-migration-bundles.sh    v2  EF Core migration bundles per context (#38)
│   └── ci/verify-context-template.sh v2  Generates a context into a throwaway copy and tests it (#174)
│
└── tools/
    └── DeviceSimulator/              v2  Remote-monitoring device simulator for live demo data (#73); a host under the architecture rules
                                              (the legacy db-migrator was deleted at #83 with the last SQL-backed services)
```

### Differences from the issue text

- **`src/Contexts/` instead of `src/Services/`.** Issue #36 names the folder `src/Services/<Context>/`. The legacy
  code already lives in `src/services/`, and the default macOS file system (APFS) is case-insensitive, so
  `src/Services` and `src/services` would be the same folder. v2 contexts therefore live in `src/Contexts/`.
  The project names are unchanged: `<Context>.Domain`, `<Context>.Api` and `<Context>.Contracts`.
- **A `<Context>.Contracts` project per context.** ADR-014 says that integration-event contracts are the only
  shared types. Each context publishes its events from its own `<Context>.Contracts` project, which is the only
  project of a context that another context may reference.
- **A `<Context>.Migrator` project per context.** The migrator applies the context's EF Core migrations, creates
  Wolverine's message store and seeds, then exits. The AppHost runs it before the Api
  ([data access](data-access.md), section 5). It is optional for the architecture tests, because a context without
  a database needs none, but the template always generates one.
- **`src/AppHost` and `src/ServiceDefaults` are created by #37**, not by this issue. The template wires the context
  into them since #174: `AddServiceDefaults()` in `Program.cs`, and an AppHost snippet in the generated
  `src/Contexts/<Name>/README.md`.
- **`src/Frontend/` instead of `src/Web/` for the v2 SPA.** The rewrite plan and #51 call it `src/Web`, which would
  be the same folder as the legacy `src/web/` on a case-insensitive file system, for the same reason as
  `src/Contexts`. Its own layout (`src/app`, `src/features/<context>`, `src/shared`) is described in
  [its README](../../src/Frontend/README.md).
- **`src/Bff` holds two projects** (#49): the BFF host and its migrator, which creates the session store and the
  Data Protection key ring in the BFF's own PostgreSQL database (`bff`). The BFF is not a context, so it has no
  Domain, Api or Contracts project; [its README](../../src/Bff/CareBridge.Bff/README.md) describes it.

### Naming

| Kind | Project and assembly name | Folder | Root namespace |
|---|---|---|---|
| Context domain | `<Context>.Domain` | `src/Contexts/<Context>/<Context>.Domain/` | `<Context>.Domain` |
| Context host | `<Context>.Api` | `src/Contexts/<Context>/<Context>.Api/` | `<Context>.Api` |
| Context events | `<Context>.Contracts` | `src/Contexts/<Context>/<Context>.Contracts/` | `<Context>.Contracts` |
| Context migrator | `<Context>.Migrator` | `src/Contexts/<Context>/<Context>.Migrator/` | `<Context>.Migrator` |
| Building block | `CareBridge.BuildingBlocks.<Block>` | `src/BuildingBlocks/CareBridge.BuildingBlocks.<Block>/` | same as the project |
| BFF | `CareBridge.Bff`, `CareBridge.Bff.Migrator` | `src/Bff/<Project>/` | same as the project |
| Tests | `<Context>.Domain.Tests`, `<Context>.Api.Tests`, `<Context>.Integration.Tests` | `tests/<Project>/` | same as the project |

`<Context>` is PascalCase, for example `CareManagement`, `Monitoring`, `Coordination`, `Notifications`, `Audit` or
`Insights` ([ADR-014](../decisions/014-right-sized-service-decomposition.md)). The architecture tests derive the
context and the layer from the project name, so do not override `AssemblyName`.

## 2. Dependency rules

```mermaid
flowchart TB
    subgraph ctxA["Context A"]
        aMigrator["A.Migrator"] --> aApi
        aApi["A.Api"] --> aDomain["A.Domain"]
        aApi --> aContracts["A.Contracts"]
    end
    subgraph ctxB["Context B"]
        bApi["B.Api"] --> bDomain["B.Domain"]
        bApi --> bContracts["B.Contracts"]
    end
    bb["CareBridge.BuildingBlocks.*"]
    legacy["Legacy v0.6<br/>CareBridge.*Service, Gateway, Shared.*"]

    bApi -->|"consumes A's integration events"| aContracts
    aContracts --> bbc["CareBridge.BuildingBlocks.Contracts"]
    bContracts --> bbc
    aApi --> bb
    bApi --> bb

    bApi -. "forbidden" .-x aDomain
    bApi -. "forbidden" .-x aApi
    aDomain -. "forbidden: infrastructure blocks" .-x bb
    aDomain -. "forbidden" .-x aApi
    aContracts -. "forbidden" .-x aDomain
    bb -. "forbidden" .-x aDomain
    aApi -. "forbidden" .-x legacy
    aApi -. "forbidden" .-x aMigrator
```

In words:

| Project | May depend on | Must not depend on |
|---|---|---|
| `<Context>.Domain` | The base class library | ASP.NET Core, EF Core, any `Microsoft.Extensions.*`, messaging, HTTP, telemetry, the infrastructure building blocks, any `*.Api`, another context's `*.Domain`, legacy code |
| `<Context>.Api` | Its own Domain and Contracts, other contexts' `*.Contracts`, `CareBridge.BuildingBlocks.*`, any infrastructure package | Another context's `*.Domain` or `*.Api`, legacy code |
| `<Context>.Contracts` | The base class library, `CareBridge.BuildingBlocks.Contracts` | Any `*.Domain` or `*.Api` (its own included), infrastructure, legacy code |
| `<Context>.Migrator` | Its own Api (for the `DbContext` and its migrations), Domain and Contracts, other contexts' `*.Contracts`, `CareBridge.BuildingBlocks.*`, ServiceDefaults | Another context's `*.Domain` or `*.Api`, legacy code. No project under `src/` may depend on a Migrator; test projects may. |
| `CareBridge.BuildingBlocks.*` | Infrastructure packages, other building blocks | Any context project, legacy code |
| `CareBridge.Bff`, `CareBridge.Bff.Migrator` | `CareBridge.BuildingBlocks.*`, ServiceDefaults, each other (the migrator uses the BFF's `DbContext`), infrastructure packages | Any context project (it reaches the contexts over HTTP through its YARP routes only), legacy code |

Two consequences of these rules are worth calling out:

- **Contexts talk through events only.** A context that needs another context's data keeps a local projection fed
  by that context's integration events ([ADR-014](../decisions/014-right-sized-service-decomposition.md),
  communication rules 1 and 2). It never calls another context's code or HTTP API; `Context_MakesNoSynchronousCalls`
  checks that no context project holds an HTTP or gRPC client (#79).
- **Contracts carry identifiers, statuses and dates, not aggregates.** Putting a domain type in an event would make
  every consumer depend on the publisher's domain model.

## 3. Vertical slices

Inside `<Context>.Api`, code is organized by feature, not by technical layer. Each use case gets one folder under
`Features/` that holds everything the use case needs:

```text
<Context>.Api/
├── Program.cs                          Host setup only: services, middleware, MapFeatures()
├── Features/
│   ├── FeatureRegistration.cs          AddFeatures() and MapFeatures(): one line per feature
│   ├── OpenExampleItem/
│   │   ├── OpenExampleItemEndpoint.cs  IEndpoint: route, request and response records, HTTP mapping
│   │   ├── OpenExampleItemValidator.cs Rules beyond attributes (IValidatableObject); only when needed
│   │   └── OpenExampleItemHandler.cs   Use case: loads and saves aggregates, calls the domain
│   └── GetExampleItem/
│       ├── GetExampleItemEndpoint.cs
│       └── GetExampleItemHandler.cs
└── Infrastructure/                     Plumbing shared by the features
    ├── InfrastructureHostingExtensions.cs  AddInfrastructure(): DbContext, messaging (outbox), telemetry
    ├── Persistence/                    <Context>DbContext, entity configurations, Migrations/
    └── Telemetry/                      <Context>Telemetry (ActivitySource) and <Context>Metrics (meter)
```

Rules of thumb:

- **The endpoint is thin.** It binds the request and calls the handler. Validation runs before it through the
  built-in Minimal API validation (`AddValidation()`), and the API building block turns every failure into RFC 9457
  ProblemDetails ([API conventions](api-conventions.md)).
- **The handler owns the use case.** It loads aggregates, calls domain methods, publishes integration events with
  `IIntegrationEventPublisher` and saves both in one transaction with `IUnitOfWork.CommitAsync` (the outbox,
  [messaging](messaging.md)). Business rules live in the Domain, not in the handler.
- **Features do not call each other.** Shared code goes to the Domain (rules) or to `Infrastructure/` (plumbing).
- **Validation lives on the request.** Use DataAnnotations (plus `[NotEmptyGuid]` and async validation attributes
  from the building block); add a `<Feature>Validator.cs` with `IValidatableObject` only for rules attributes cannot
  express.
- **Mediator libraries are not used.** Endpoints call handlers directly; MediatR is dropped
  ([ADR-015](../decisions/015-technology-stack-and-version-policy.md)), and Wolverine handles messages (#39).

## 4. Scaffolding a context

The `carebridge-context` template in `templates/carebridge-context/` generates a context that builds with zero
warnings under the repository settings and has passing tests. It is wired to every platform building block:
ServiceDefaults, the API conventions, PostgreSQL through EF Core with an initial migration, a migrator, the
transactional outbox and the context's own telemetry. Its [README](../../templates/carebridge-context/README.md)
lists what each building block contributes.

The template writes to `src/Contexts/<Name>/`, `tests/` and `contracts/events/` relative to the output folder, so
run it from the repository root with `-o .`:

```bash
# Once per clone (or after the template changes)
dotnet new install ./templates/carebridge-context

# From the repository root
dotnet new carebridge-context -n CareManagement -o .

# Add the projects to the solution.
# --include-references false avoids a 'dotnet sln add' failure in SDK 11.0.100 when a referenced project,
# such as CareBridge.BuildingBlocks.Contracts, is already in the solution.
dotnet sln CareBridge.slnx add --include-references false \
  src/Contexts/CareManagement/*/*.csproj \
  tests/CareManagement.*.Tests/*.csproj

dotnet build CareBridge.slnx

# The Docker tests (PostgreSQL 18, Service Bus emulator) are skipped without Docker.
dotnet test CareBridge.slnx
```

Then wire the context into the AppHost with the snippet in the generated `src/Contexts/<Name>/README.md`.

> Running `dotnet new carebridge-context -n <Name> -o src/Contexts/<Name>` instead would nest the tests inside the
> context folder and break the relative project references. Always use `-o .` from the repository root.

It generates:

| Path | Contents |
|---|---|
| `src/Contexts/<Name>/<Name>.Domain/` | `ExampleItems/ExampleItem.cs`: a sample aggregate with a factory that enforces invariants and a state transition that rejects an invalid move. No package references. |
| `src/Contexts/<Name>/<Name>.Contracts/` | `ExampleItemOpened.cs`: a sample integration event implementing `IIntegrationEvent`, with its wire identity `[IntegrationEvent("carebridge.<name-in-kebab-case>.example-item-opened", version: 1)]` and a PHI-free payload. References `CareBridge.BuildingBlocks.Contracts` only. See the [event contract policy](../architecture/event-contract-policy.md). |
| `src/Contexts/<Name>/<Name>.Api/` | Minimal API host on `AddServiceDefaults()` and `MapDefaultEndpoints()` with two vertical slices, `POST /api/v1/example-items` (`OpenExampleItem`) and `GET /api/v1/example-items/{id}` (`GetExampleItem`), each with endpoint, validator and handler. Each endpoint requires one permission (`RequirePermission`) and `AddCareBridgeSecurity` validates every request's token ([security guide](security.md)). `OpenExampleItem` saves the item, with the token's subject in its audit columns, and publishes `ExampleItemOpened` through the outbox in one transaction, and records a span and a metric. `Infrastructure/` holds `<Name>DbContext` (`ApplyCareBridgeConventions`, Wolverine's tables), its initial migration, the messaging set-up (`AddCareBridgeMessaging`) and the `CareBridge.<Name>` ActivitySource and meter. |
| `src/Contexts/<Name>/<Name>.Migrator/` | Worker that runs `RunMigrationWorkerAsync`: the EF Core migrations, Wolverine's message store (`AddMessageStore()`) and an optional seeder that adds one synthetic item. |
| `src/Contexts/<Name>/README.md` | The AppHost snippet and how to add a migration or change a contract. |
| `contracts/events/`, `tests/Contracts.Tests/Snapshots/` | The JSON Schema of `carebridge.<name-in-kebab-case>.example-item-opened.v1` and its snapshot, so the contract tests pass without an export. |
| `tests/<Name>.Domain.Tests/` | xUnit v3 and Shouldly tests for the aggregate, using `TestClock` from `CareBridge.BuildingBlocks.Testing` (6 tests). |
| `tests/<Name>.Api.Tests/` | `WebApplicationFactory` tests on PostgreSQL 18, migrated by the real migrator, with Wolverine's transports stubbed: both endpoints with the validation problem and 404 paths, the span and metric, and the health endpoints (`[IntegrationFact]`). Tests without Docker check that the migrations match the model, the model conventions and the metric names, and `Security/AuthorizationMatrixTests` runs the authorization matrix: completeness, every persona against every endpoint, anonymous and invalid tokens ([security guide](security.md#5-the-authorization-matrix-tests)). |
| `tests/<Name>.Integration.Tests/` | The migrator on an empty database and run twice, and an outbox test that reads the published event from the Service Bus emulator through a test subscription (PostgreSQL 18 and the emulator; `[IntegrationFact]`). |

After generating, replace `ExampleItem` with the context's real aggregates and features, and adjust the route
group in `FeatureRegistration.cs`. Give each endpoint the permission of its area in ADR-018 §4 (the template borrows
`cases.read` and `cases.write`) and update the matrix in `tests/<Name>.Api.Tests/Security/AuthorizationMatrixTests.cs`
to match. Replace `ExampleItemOpened` with the context's events from the
[planned catalog](../architecture/event-contract-policy.md#7-planned-v2-event-catalog), export their schemas and
delete the sample's schema and snapshot files. Replace the initial migration with one for the real model. Run
`dotnet restore CareBridge.slnx` and commit the new `packages.lock.json` files, plus the updated ones of
`tests/Architecture.Tests` and `tests/Contracts.Tests` (CI restores in locked mode). Nothing else needs
registering: the architecture tests (section 5) and the contract tests (`tests/Contracts.Tests`) find the new
context on their own.

### How the template is verified

`scripts/ci/verify-context-template.sh`, run by the `context-template` CI job, installs the template into a private
template hive and generates a `TemplateCheck` context into a throwaway copy of the repository. In that copy it checks
that every expected file exists and that no `SampleContext` name or TODO for #37, #38, #39, #42 or #50 is left. The
template ships no NuGet lock files, so the script writes them as a developer's first restore does: it restores the
generated projects, `Architecture.Tests` and `Contracts.Tests` without locked mode and fails if any other lock file
changed. It then builds the generated projects, `Architecture.Tests` and `Contracts.Tests` with a locked restore and
`-warnaserror` and runs
`dotnet format --verify-no-changes`. Last, it runs the generated tests with Docker required, the architecture tests
with the skip policy (none may be skipped once a context exists) and the contract tests. The repository itself is
never written to. Run it locally the same way; it needs Docker:

```bash
scripts/ci/verify-context-template.sh                 # or pass another context name
```

To uninstall the template: `dotnet new uninstall ./templates/carebridge-context` (or the absolute path it was
installed from, as listed by `dotnet new uninstall`).

## 5. Architecture tests

`tests/Architecture.Tests` checks the dependency rules with [ArchUnitNET](https://github.com/TNG/ArchUnitNET)
(`TngTech.ArchUnitNET.xUnitV3`) on every `dotnet test` run. It is layer 7 of the
[test strategy](../testing/test-strategy.md).

### Rules

| Test | Rule | Checked for |
|---|---|---|
| `Domain_DoesNotDependOnInfrastructure` | A Domain project does not use types from ASP.NET Core, EF Core, `Microsoft.Extensions.*`, `Microsoft.Data.*`, `System.Data.*`, `System.Net.Http`, Npgsql, Wolverine, JasperFx, Azure SDKs, RabbitMQ, MassTransit, Dapper, gRPC, YARP, OpenTelemetry, Serilog, or the Api, Data, Messaging, Observability and Security building blocks. | Each context |
| `Domain_DoesNotDependOnApi` | A Domain project does not use types from any `*.Api` project, its own included. | Each context |
| `Context_DoesNotReachIntoOtherContexts` | No project of a context, its Migrator included, uses types from another context's `*.Domain` or `*.Api`. Other contexts' `*.Contracts` are allowed. | Each context |
| `Migrator_IsNotUsedByOtherProjects` | No v2 assembly other than the Migrator itself uses types from a context's `*.Migrator`. | Each context that has a Migrator |
| `Context_MakesNoSynchronousCalls` | No project of a context uses an outbound client: `HttpClient`, `HttpMessageInvoker`, `HttpMessageHandler`, `DelegatingHandler`, `HttpClientHandler`, `SocketsHttpHandler`, `IHttpClientFactory`, the `AddHttpClient` registrations (`HttpClientFactoryServiceCollectionExtensions`, `IHttpClientBuilder`) or a gRPC client (`GrpcChannel`, `ClientBase`). Contexts learn about each other from integration events only (#79); the v0.6 Care Plan Service looked alerts up over HTTP inside an event handler. | Each context |
| `Contracts_HoldIntegrationEventsOnly` | A Contracts project does not use types from any `*.Domain` or `*.Api` project, or from infrastructure. | Each context |
| `V2Code_DoesNotDependOnLegacyCode` | No v2 assembly uses types from a legacy project (`src/services`, `src/gateway`, `src/shared`, `tools`). | Each context project and building block |
| `BuildingBlock_DoesNotDependOnContexts` | A building block does not use types from any context project. | Each building block |
| `V2Code_DoesNotCreatePrincipals` | No v2 assembly creates a principal or an authentication handler: no `ClaimsIdentity`, `CaseSensitiveClaimsIdentity`, `GenericIdentity`, `GenericPrincipal`, `AuthenticationTicket` or `AuthenticationHandler<T>` (ADR-018 §3, no mock authentication). Principals come only from validated tokens. The Testing building block is exempt. In the BFF, only the `CareBridge.Bff.Authentication` and `CareBridge.Bff.Sessions` namespaces may use `ClaimsIdentity` and `AuthenticationTicket`: they trim the identity of the validated ID token and store the cookie handler's tickets. | Each context project, building block and BFF project |
| `Host_DoesNotReachIntoContexts` | The BFF and its migrator use no type from a context's `*.Domain`, `*.Api` or `*.Migrator` (ADR-014, ADR-018 §1). | Each project under `src/Bff` |

`SolutionLayoutTests` adds structural checks that the rules rely on: context projects are named
`<Context>.Domain|Api|Contracts|Migrator` and sit in `src/Contexts/<Context>/`, every context has the Domain, Api
and Contracts projects (the Migrator is optional; see "Domain-first and contracts-first contexts" below), no project under `src/` has a
`ProjectReference` to a Migrator,
Domain projects use `Microsoft.NET.Sdk` without a `FrameworkReference`, every Api project references
`CareBridge.BuildingBlocks.Security` (#50), building blocks are named
`CareBridge.BuildingBlocks.*`, the projects under `src/Bff` reference only `src/BuildingBlocks`, `src/ServiceDefaults`
and `src/Bff` (#49), and the legacy project scan finds the legacy code.

The rules leave out the `JasperFx.Generated` namespace. JasperFx's source generator adds a type with the same full
name to every assembly that references Wolverine, so ArchUnitNET would see a dependency between any two such
assemblies, a context and a building block for example. `ArchitectureRules.GeneratedNamespaces` lists the
namespace, and the `GeneratedTypeStandIn.cs` fixtures prove that the filter is needed.

### How new code is covered automatically

- `Architecture.Tests.csproj` references `src/Contexts/*/*/*.csproj`, `src/BuildingBlocks/*/*.csproj` and
  `src/Bff/*/*.csproj` through wildcards, so every v2 project is built and copied next to the tests without editing the test project.
- At run time, `RepositoryLayout` scans the same folders, and the legacy folders, and `V2Catalog` loads each
  project's assembly by name. The rules are xUnit theories over that catalog: one row per context, per v2
  assembly, per building block or per BFF project.
- A project that was not built next to the tests fails the run with an explanation instead of being skipped.

While `src/Contexts/` was empty (until M3), the per-context theories had no data and were reported as skipped
(`SkipTestWithoutData`). Since `CareManagement.Domain` (#61) they run for every context, and the CI skip policy
(`scripts/ci/check-architecture-skips.sh`) fails the `architecture-tests` job if any of them is skipped.

### Domain-first and contracts-first contexts

A context may be built domain-first: its Domain project and `<Context>.Domain.Tests` land first, and the Api and
Contracts projects follow in later issues (CareManagement: Domain in #61, Api in #63, Contracts in #65). It may also be
built contracts-first: its Contracts project lands first because another context consumes its events before it exists,
and the producer owns the contract (Coordination: `TaskCompleted` and `AppointmentCompleted`, consumed by
care-management since #65).

Such a context is listed in `SolutionLayoutTests.ContextsUnderConstruction` with the layer it started with (`Domain` or
`Contracts`) and the issues that complete it. For a listed context, `Context_HasDomainApiAndContractsProjects` requires
that layer only, and it fails as soon as the Domain, Api and Contracts projects all exist, so the issue that completes
the context also removes the entry. `ContextsUnderConstruction_AreExistingContexts` fails for an entry that names no
context. Every other rule runs against the projects the context has; a rule that needs a missing project (for example
the Domain rules of a contracts-first context) has nothing to check and passes.

No context is under construction today. Coordination was the first contracts-first context: listed from #65 (its
Contracts) until #77 added its Domain and Api projects.

### Proving the rules fail on a violation

A rule that matches nothing passes silently, so `RuleSelfTests` runs every rule against fixture assemblies in
`tests/Architecture.Fixtures/`:

| Fixture | Role |
|---|---|
| `ArchFixture.Alpha.Domain`, `.Api`, `.Contracts`, `.Migrator` | A clean context. Every rule must pass. Its Domain and Contracts each hold a `JasperFx.Generated.DiscoveredEventModels` stand-in, as the JasperFx source generator would. |
| `ArchFixture.Beta.Domain` | Uses ASP.NET Core (`IResult`) and EF Core (`DbContext`), its own Api, `ArchFixture.Alpha.Domain`, and the legacy `CareBridge.Shared.Contracts`. |
| `ArchFixture.Beta.Api` | Uses `ArchFixture.Alpha.Api` (forbidden), `ArchFixture.Alpha.Contracts` (allowed) and its own Migrator (forbidden), and creates a `ClaimsIdentity` (`BetaImpersonation`, forbidden). |
| `ArchFixture.Beta.Migrator` | Uses `ArchFixture.Alpha.Api` (forbidden). |
| `ArchFixture.Beta.Contracts` | An event that carries a `BetaGadget` domain aggregate. |
| `ArchFixture.BuildingBlocks.Leaky` | A building block that uses `ArchFixture.Alpha.Domain`. The host rule uses it as a BFF that reached into a context. |

For each deliberate violation the self-test asserts that the same `rule.Check(...)` call the real tests use
throws `FailedArchRuleException`, and that the report names both the offending type and the forbidden dependency.
It also asserts that Beta's use of Alpha's Contracts is not reported. The fixtures live outside `src/`, so the
repository scan never mistakes them for real contexts.

A real violation fails like this (from a manual check with a generated context whose Domain used `IResult`):

```text
Failed Architecture.Tests.V2ArchitectureTests.Domain_DoesNotDependOnInfrastructure(context: "TemplateCheck")
  ArchUnitNET.xUnitV3.FailedArchRuleException : "Types that reside in assembly "TemplateCheck.Domain, ..." should
  not depend on any types that reside in namespace with full name matching "^(Microsoft\.AspNetCore|...
  because TemplateCheck.Domain must stay pure: no ASP.NET Core, EF Core, messaging or other infrastructure (ADR-014)" failed:
    TemplateCheck.Domain.Violation does depend on "Microsoft.AspNetCore.Http.IResult" and "Microsoft.AspNetCore.Http.Results"
```

### Running them

```bash
dotnet test tests/Architecture.Tests                 # architecture tests only
dotnet test CareBridge.slnx                          # everything, including the architecture tests
dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~RuleSelfTests"   # self-tests only
```

## 6. Test projects and xUnit v3

New v2 test projects use xUnit v3 ([ADR-019](../decisions/019-test-strategy-and-quality-gates.md)), Shouldly and,
for API tests, `Microsoft.AspNetCore.Mvc.Testing`. The legacy `tests/unit` projects stay on xUnit v2 until they are
deleted at the cutovers.

Because both kinds of project run under one `dotnet test`, the v2 projects use the `xunit.v3.mtp-off` package with
`xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`. That is xUnit v3 without its Microsoft Testing Platform
runner: the default `xunit.v3` 4.x package brings Microsoft Testing Platform v2, which the .NET 11 SDK refuses to
run in the VSTest mode that the legacy projects need. The switch of `dotnet test` to Microsoft Testing Platform
(the `test` runner setting in `global.json`) and of the v2 projects to the default `xunit.v3` package waits until the
last legacy test project is deleted at the cutovers (#68, #76, #83, #89); #43 decided to stay on VSTest until then.

The shared test harness, test categories and coverage are described in
[How to write tests](../testing/how-to-write-tests.md).

`tests/Directory.Build.props` suppresses CA1707 so test methods can use the `Method_Scenario_ExpectedResult`
naming convention.
