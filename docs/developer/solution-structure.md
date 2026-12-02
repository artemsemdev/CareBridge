# Solution Structure

**Document type:** Developer guide
**Last updated:** 2026-12-02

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
├── src/
│   ├── AppHost/                      v2  Aspire AppHost (#37) and CareBridge.Hosting, its shared helpers (#38)
│   ├── ServiceDefaults/              v2  Aspire ServiceDefaults: telemetry, health, resilience (#37)
│   ├── BuildingBlocks/               v2  Shared libraries, one folder per block (see README.md there)
│   │   ├── CareBridge.BuildingBlocks.Contracts/
│   │   ├── CareBridge.BuildingBlocks.Data/   PostgreSQL + EF Core conventions, migration worker (#38)
│   │   ├── CareBridge.BuildingBlocks.Observability/   Telemetry names, metric conventions, trace context in messages (#42)
│   │   └── CareBridge.BuildingBlocks.Testing/      Test harness, referenced by test projects only (#43)
│   ├── Contexts/                     v2  One folder per bounded context (empty until M3)
│   │   └── <Context>/
│   │       ├── <Context>.Domain/
│   │       ├── <Context>.Api/
│   │       └── <Context>.Contracts/
│   ├── Bff/                          v2  OIDC session, YARP, SignalR (M2, not created yet)
│   ├── Web/                          v2  React SPA (M2, not created yet)
│   │
│   ├── gateway/                      legacy  CareBridge.Gateway
│   ├── services/                     legacy  9 CareBridge.*Service / CareGapEngine projects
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
│   ├── AcceptanceCases.Tests/        v2  Runs the catalogs against the legacy code until the cutovers
│   ├── BuildingBlocks.Testing.Tests/ v2  Self-tests of the test harness (with BuildingBlocks.Testing.SampleAppHost)
│   ├── Architecture.Tests/           v2  ArchUnitNET rules (this guide, section 5)
│   ├── Architecture.Fixtures/        v2  Deliberately good and bad assemblies for the rule self-tests
│   ├── Contracts.Tests/              v2  Event schema snapshots, compatibility check and PHI guard (#40)
│   ├── Contracts.Fixtures/           v2  Breaking-change and PHI-leaking events for the contract self-tests
│   ├── BuildingBlocks.Data.Tests/    v2  Data block: migration, convention and Aspire tests (#38)
│   ├── BuildingBlocks.Observability.Tests/  v2  Trace context, metric conventions and export, legacy RabbitMQ spans (#42)
│   ├── Data.Sample/                  v2  Test-only sample context, migrator, API and AppHost (#38)
│   └── unit/                         legacy  7 xUnit v2 projects, 140 tests
│
├── scripts/
│   └── build-migration-bundles.sh    v2  EF Core migration bundles per context (#38)
│
└── tools/
    └── db-migrator/                  legacy  Removed with the last legacy service
```

### Differences from the issue text

- **`src/Contexts/` instead of `src/Services/`.** Issue #36 names the folder `src/Services/<Context>/`. The legacy
  code already lives in `src/services/`, and the default macOS file system (APFS) is case-insensitive, so
  `src/Services` and `src/services` would be the same folder. v2 contexts therefore live in `src/Contexts/`.
  The project names are unchanged: `<Context>.Domain`, `<Context>.Api` and `<Context>.Contracts`.
- **A `<Context>.Contracts` project per context.** ADR-014 says that integration-event contracts are the only
  shared types. Each context publishes its events from its own `<Context>.Contracts` project, which is the only
  project of a context that another context may reference.
- **`src/AppHost` and `src/ServiceDefaults` are created by #37**, not by this issue. Until both are merged, the
  generated `Program.cs` carries a `// TODO(#37): builder.AddServiceDefaults()` marker.
- **`src/Bff` and `src/Web` are created in M2.** They are listed here so the layout is complete.

### Naming

| Kind | Project and assembly name | Folder | Root namespace |
|---|---|---|---|
| Context domain | `<Context>.Domain` | `src/Contexts/<Context>/<Context>.Domain/` | `<Context>.Domain` |
| Context host | `<Context>.Api` | `src/Contexts/<Context>/<Context>.Api/` | `<Context>.Api` |
| Context events | `<Context>.Contracts` | `src/Contexts/<Context>/<Context>.Contracts/` | `<Context>.Contracts` |
| Building block | `CareBridge.BuildingBlocks.<Block>` | `src/BuildingBlocks/CareBridge.BuildingBlocks.<Block>/` | same as the project |
| Tests | `<Context>.Domain.Tests`, `<Context>.Api.Tests`, `<Context>.Integration.Tests` | `tests/<Project>/` | same as the project |

`<Context>` is PascalCase, for example `CareManagement`, `Monitoring`, `Coordination`, `Notifications`, `Audit` or
`Insights` ([ADR-014](../decisions/014-right-sized-service-decomposition.md)). The architecture tests derive the
context and the layer from the project name, so do not override `AssemblyName`.

## 2. Dependency rules

```mermaid
flowchart TB
    subgraph ctxA["Context A"]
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
```

In words:

| Project | May depend on | Must not depend on |
|---|---|---|
| `<Context>.Domain` | The base class library | ASP.NET Core, EF Core, any `Microsoft.Extensions.*`, messaging, HTTP, telemetry, the infrastructure building blocks, any `*.Api`, another context's `*.Domain`, legacy code |
| `<Context>.Api` | Its own Domain and Contracts, other contexts' `*.Contracts`, `CareBridge.BuildingBlocks.*`, any infrastructure package | Another context's `*.Domain` or `*.Api`, legacy code |
| `<Context>.Contracts` | The base class library, `CareBridge.BuildingBlocks.Contracts` | Any `*.Domain` or `*.Api` (its own included), infrastructure, legacy code |
| `CareBridge.BuildingBlocks.*` | Infrastructure packages, other building blocks | Any context project, legacy code |

Two consequences of these rules are worth calling out:

- **Contexts talk through events only.** A context that needs another context's data keeps a local projection fed
  by that context's integration events ([ADR-014](../decisions/014-right-sized-service-decomposition.md),
  communication rules 1 and 2). It never calls another context's code or HTTP API.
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
└── Infrastructure/                     Persistence, messaging, projections (shared by the features)
```

Rules of thumb:

- **The endpoint is thin.** It binds the request and calls the handler. Validation runs before it through the
  built-in Minimal API validation (`AddValidation()`), and the API building block turns every failure into RFC 9457
  ProblemDetails ([API conventions](api-conventions.md)).
- **The handler owns the use case.** It loads aggregates, calls domain methods, saves, and (from #39) publishes
  integration events through the outbox. Business rules live in the Domain, not in the handler.
- **Features do not call each other.** Shared code goes to the Domain (rules) or to `Infrastructure/` (plumbing).
- **Validation lives on the request.** Use DataAnnotations (plus `[NotEmptyGuid]` and async validation attributes
  from the building block); add a `<Feature>Validator.cs` with `IValidatableObject` only for rules attributes cannot
  express.
- **Mediator libraries are not used.** Endpoints call handlers directly; MediatR is dropped
  ([ADR-015](../decisions/015-technology-stack-and-version-policy.md)), and Wolverine handles messages (#39).

## 4. Scaffolding a context

The `carebridge-context` template in `templates/carebridge-context/` generates a context that builds with zero
warnings under the repository settings and has passing tests.

The template writes to `src/Contexts/<Name>/` and `tests/` relative to the output folder, so run it from the
repository root with `-o .`:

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

# Export the JSON Schema of the context's integration events to contracts/events/ and accept their snapshots.
# Until this runs, the contract tests fail with "contracts/events/<type>.v1.schema.json is missing".
CAREBRIDGE_EXPORT_EVENT_SCHEMAS=true dotnet test tests/Contracts.Tests

dotnet test CareBridge.slnx
```

> Running `dotnet new carebridge-context -n <Name> -o src/Contexts/<Name>` instead would nest the tests inside the
> context folder and break the relative project references. Always use `-o .` from the repository root.

It generates:

| Path | Contents |
|---|---|
| `src/Contexts/<Name>/<Name>.Domain/` | `ExampleItems/ExampleItem.cs`: a sample aggregate with a factory that enforces invariants and a state transition that rejects an invalid move. No package references. |
| `src/Contexts/<Name>/<Name>.Contracts/` | `ExampleItemOpened.cs`: a sample integration event implementing `IIntegrationEvent`, with its wire identity `[IntegrationEvent("carebridge.<name-in-kebab-case>.example-item-opened", version: 1)]` and a PHI-free payload. References `CareBridge.BuildingBlocks.Contracts` only. See the [event contract policy](../architecture/event-contract-policy.md). |
| `src/Contexts/<Name>/<Name>.Api/` | Minimal API host with two vertical slices, `POST /api/v1/example-items` (`OpenExampleItem`) and `GET /api/v1/example-items/{id}` (`GetExampleItem`), each with endpoint, validator and handler. An in-memory store in `Infrastructure/` stands in for EF Core until #38. `Program.cs` has the `// TODO(#37): builder.AddServiceDefaults()` marker. |
| `tests/<Name>.Domain.Tests/` | xUnit v3 and Shouldly tests for the aggregate, using `TestClock` from `CareBridge.BuildingBlocks.Testing` (6 tests). |
| `tests/<Name>.Api.Tests/` | `WebApplicationFactory` tests for both endpoints, including the validation problem and 404 paths (5 tests). |
| `tests/<Name>.Integration.Tests/` | One `[IntegrationFact]` on a fresh PostgreSQL 18 database from `PostgresFixture` (needs Docker; `Category=Integration`). |

After generating, replace `ExampleItem` with the context's real aggregates and features, and adjust the route
group in `FeatureRegistration.cs`. Replace `ExampleItemOpened` with the context's events from the
[planned catalog](../architecture/event-contract-policy.md#7-planned-v2-event-catalog), export their schemas and
delete the sample's schema file. Nothing else needs registering: the architecture tests (section 5) and the
contract tests (`tests/Contracts.Tests`) find the new context on their own.

To uninstall the template: `dotnet new uninstall ./templates/carebridge-context` (or the absolute path it was
installed from, as listed by `dotnet new uninstall`).

## 5. Architecture tests

`tests/Architecture.Tests` checks the dependency rules with [ArchUnitNET](https://github.com/TNG/ArchUnitNET)
(`TngTech.ArchUnitNET.xUnitV3`) on every `dotnet test` run. It is layer 7 of the
[test strategy](../testing/test-strategy.md).

### Rules

| Test | Rule | Checked for |
|---|---|---|
| `Domain_DoesNotDependOnInfrastructure` | A Domain project does not use types from ASP.NET Core, EF Core, `Microsoft.Extensions.*`, `Microsoft.Data.*`, `System.Data.*`, `System.Net.Http`, Npgsql, Wolverine, JasperFx, Azure SDKs, RabbitMQ, MassTransit, Dapper, gRPC, YARP, OpenTelemetry, Serilog, or the Api, Data, Messaging and Observability building blocks. | Each context |
| `Domain_DoesNotDependOnApi` | A Domain project does not use types from any `*.Api` project, its own included. | Each context |
| `Context_DoesNotReachIntoOtherContexts` | No project of a context uses types from another context's `*.Domain` or `*.Api`. Other contexts' `*.Contracts` are allowed. | Each context |
| `Contracts_HoldIntegrationEventsOnly` | A Contracts project does not use types from any `*.Domain` or `*.Api` project, or from infrastructure. | Each context |
| `V2Code_DoesNotDependOnLegacyCode` | No v2 assembly uses types from a legacy project (`src/services`, `src/gateway`, `src/shared`, `tools`). | Each context project and building block |
| `BuildingBlock_DoesNotDependOnContexts` | A building block does not use types from any context project. | Each building block |

`SolutionLayoutTests` adds structural checks that the rules rely on: context projects are named
`<Context>.Domain|Api|Contracts` and sit in `src/Contexts/<Context>/`, every context has all three projects,
Domain projects use `Microsoft.NET.Sdk` without a `FrameworkReference`, building blocks are named
`CareBridge.BuildingBlocks.*`, and the legacy project scan finds the legacy code.

### How new code is covered automatically

- `Architecture.Tests.csproj` references `src/Contexts/*/*/*.csproj` and `src/BuildingBlocks/*/*.csproj` through
  wildcards, so every v2 project is built and copied next to the tests without editing the test project.
- At run time, `RepositoryLayout` scans the same folders, and the legacy folders, and `V2Catalog` loads each
  project's assembly by name. The rules are xUnit theories over that catalog: one row per context, per v2
  assembly or per building block.
- A project that was not built next to the tests fails the run with an explanation instead of being skipped.

While `src/Contexts/` is empty (until M3), the per-context theories have no data and are reported as skipped
(`SkipTestWithoutData`). The legacy and building-block rules already run against
`CareBridge.BuildingBlocks.Contracts`.

### Proving the rules fail on a violation

A rule that matches nothing passes silently, so `RuleSelfTests` runs every rule against fixture assemblies in
`tests/Architecture.Fixtures/`:

| Fixture | Role |
|---|---|
| `ArchFixture.Alpha.Domain`, `.Api`, `.Contracts` | A clean context. Every rule must pass. |
| `ArchFixture.Beta.Domain` | Uses ASP.NET Core (`IResult`) and EF Core (`DbContext`), its own Api, `ArchFixture.Alpha.Domain`, and the legacy `CareBridge.Shared.Contracts`. |
| `ArchFixture.Beta.Api` | Uses `ArchFixture.Alpha.Api` (forbidden) and `ArchFixture.Alpha.Contracts` (allowed). |
| `ArchFixture.Beta.Contracts` | An event that carries a `BetaGadget` domain aggregate. |
| `ArchFixture.BuildingBlocks.Leaky` | A building block that uses `ArchFixture.Alpha.Domain`. |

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
