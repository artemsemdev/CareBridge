# How to Write Tests

**Document type:** Developer guide
**Last updated:** 2026-12-02

This guide is the practical companion to the [test strategy](test-strategy.md) ([ADR-019](../decisions/019-test-strategy-and-quality-gates.md)).
It shows how to run the .NET suites, how to use the shared harness in `CareBridge.BuildingBlocks.Testing`, how to
work with the acceptance-case catalogs, and how to measure coverage. It was introduced by
[#43](https://github.com/artemsemdev/CareBridge/issues/43). The SPA's tests (Vitest, React Testing Library, MSW,
axe-core) are in [section 8](#8-frontend-tests-the-v2-spa), the end-to-end tests (Playwright) in
[section 9](#9-end-to-end-tests-playwright).

---

## 1. Running the tests

```bash
dotnet test CareBridge.slnx                                   # everything: unit, architecture, acceptance, integration
dotnet test CareBridge.slnx --filter "Category!=Integration"  # everything that does not need Docker
dotnet test CareBridge.slnx --filter "Category=Integration"   # only the Docker-dependent tests
dotnet test tests/BuildingBlocks.Testing.Tests                # one project
scripts/test-coverage.sh                                      # everything, with a coverage report (section 7)
```

### Test categories

| Category | How a test gets it | Needs | Runs by default |
|---|---|---|---|
| (none): unit, property, architecture, acceptance catalogs, component | Plain `[Fact]` / `[Theory]` | Nothing | Always |
| `Integration` | `[IntegrationFact]` / `[IntegrationTheory]` from `CareBridge.BuildingBlocks.Testing.Categories` | Docker | When Docker answers; reported as **skipped** otherwise |

Contract tests (`tests/Contracts.Tests`, #40) and the API tests use no category: they run in-process and always run.

`[IntegrationFact]` adds the trait `Category=Integration` (so `--filter` can select or exclude it) and skips the test
when Docker is not available. A plain `dotnet test` therefore works on a laptop without Docker. **CI sets
`CAREBRIDGE_REQUIRE_DOCKER=true`**: integration tests then always run, and a missing Docker endpoint fails them
instead of silently skipping them.

The first full local run looked like this (2026-12-02, Apple Silicon, Docker Desktop, Rosetta off, before the first
context; every `CareBridge.*.UnitTests` project in it is deleted since #89):

```text
Passed!  - Failed: 0, Passed: 27, Skipped: 0, Total: 27 - CareBridge.ReportingService.UnitTests.dll
Passed!  - Failed: 0, Passed: 19, Skipped: 0, Total: 19 - CareBridge.CareGapEngine.UnitTests.dll
Passed!  - Failed: 0, Passed: 11, Skipped: 0, Total: 11 - CareBridge.AppointmentService.UnitTests.dll
Passed!  - Failed: 0, Passed: 44, Skipped: 0, Total: 44 - CareBridge.AuditService.UnitTests.dll
Passed!  - Failed: 0, Passed: 18, Skipped: 0, Total: 18 - CareBridge.Contracts.UnitTests.dll
Passed!  - Failed: 0, Passed: 18, Skipped: 0, Total: 18 - CareBridge.TaskService.UnitTests.dll
Passed!  - Failed: 0, Passed:  3, Skipped: 0, Total:  3 - CareBridge.CaseService.UnitTests.dll
Passed!  - Failed: 0, Passed: 51, Skipped: 0, Total: 51 - AcceptanceCases.Tests.dll
Passed!  - Failed: 0, Passed: 22, Skipped: 7, Total: 29 - Architecture.Tests.dll
Passed!  - Failed: 0, Passed: 83, Skipped: 0, Total: 83 - BuildingBlocks.Testing.Tests.dll
```

The 7 skipped architecture tests are the per-context rules, which have no data until the first context exists (M3).
`CareBridge.CaseService.UnitTests` was deleted with the Case Service at the care-management cutover (#68); its cases
are covered by `CareManagement.Api.Tests` and `CareManagement.Domain.Tests`. `CareBridge.CareGapEngine.UnitTests` was
deleted with the Care-Gap Engine at the monitoring cutover (#76), and `AcceptanceCases.Tests` lost its 19 legacy
threshold runs with it; the threshold catalog runs in `Monitoring.Domain.Tests`
(`ThresholdAcceptanceCasesTests`). `CareBridge.TaskService.UnitTests` and `CareBridge.AppointmentService.UnitTests`
were deleted with their services at the coordination cutover (#83); the task and appointment catalogs run in
`Coordination.Domain.Tests` (`TaskAcceptanceCasesTests`, `AppointmentAcceptanceCasesTests`). The last legacy test
projects, `CareBridge.AuditService.UnitTests`, `CareBridge.ReportingService.UnitTests` and
`CareBridge.Contracts.UnitTests`, were deleted with the legacy code at the audit cutover (#89), and `tests/unit` with
them; the audit catalogs run in `Audit.Domain.Tests` and `Audit.Integration.Tests`.
With `--filter "Category!=Integration"`, `BuildingBlocks.Testing.Tests` runs 76 tests instead of 83.

### xUnit v3 in VSTest mode

v2 test projects use xUnit v3 through the **`xunit.v3.mtp-off`** package with `xunit.runner.visualstudio` and
`Microsoft.NET.Test.Sdk`, under VSTest-mode `dotnet test`. They were chosen so that they could run next to the legacy
xUnit v2 projects in `tests/unit`: the default `xunit.v3` 4.x package brings Microsoft Testing Platform v2, which the
.NET 11 SDK could not run next to them. The legacy test projects are gone since the last cutover (#89), so nothing
blocks the switch to Microsoft Testing Platform (the `test` runner in `global.json` and the default `xunit.v3`
package) any more; until it is made, the projects stay in VSTest mode. That decision is recorded on #43.

A new test project therefore references:

```xml
<PackageReference Include="coverlet.collector" />
<PackageReference Include="Microsoft.NET.Test.Sdk" />
<PackageReference Include="Shouldly" />
<PackageReference Include="xunit.v3.mtp-off" />
<PackageReference Include="xunit.runner.visualstudio" />
<ProjectReference Include="..\..\src\BuildingBlocks\CareBridge.BuildingBlocks.Testing\CareBridge.BuildingBlocks.Testing.csproj" />
```

The `carebridge-context` template already generates `<Name>.Domain.Tests`, `<Name>.Api.Tests` and
`<Name>.Integration.Tests` set up this way ([solution structure §4](../developer/solution-structure.md#4-scaffolding-a-context)).

## 2. The test harness: `CareBridge.BuildingBlocks.Testing`

A class library that only test projects reference. The architecture tests check it like every building block: it
must not reference a context. Its own tests are in `tests/BuildingBlocks.Testing.Tests`.

| Namespace | What it gives you |
|---|---|
| `…Testing.Categories` | `[IntegrationFact]`, `[IntegrationTheory]`, `DockerAvailability`, `TestCategories` |
| `…Testing.Containers` | `PostgresFixture`, `ServiceBusEmulatorFixture`, `ServiceBusEmulatorConfig`, `GeneratedSecret` |
| `…Testing.DistributedApplications` | `AspireAppFixture<TAppHost>`, `AspireEmulatorWorkarounds` |
| `…Testing.Time` | `TestClock` and `FakeTimeProvider` extensions |
| `…Testing.Data` | `Builder<TSelf, T>`, `SyntheticData`, `APatient` builder, `Patients` Object Mother |
| `…Testing.Auth` | `Personas` (Cora, Dr. Lee, Omar, Ava), `PersonaPrincipal`, `TestTokenIssuer`, `UseCareBridgeTestTokens`, the authorization-matrix kit (`EndpointAuthorizationMatrix`, `EndpointAuthorizationAudit`, `AuthorizationMatrixClient`, `AuthorizationProbe`) |
| `…Testing.Waiting` | `Eventually.UntilAsync` / `Eventually.ReturnsAsync` |
| `…Testing.AcceptanceCases` | `AcceptanceCaseCatalog`, `AcceptanceCase`, `CatalogCase<T>` |

### PostgreSQL

`PostgresFixture` starts one `postgres:18` container. **Isolation is a fresh database per test class or per test**:
`CreateDatabaseAsync` runs `CREATE DATABASE` on the shared server, which takes milliseconds, needs no cleanup, and
works with EF Core migrations. We chose this over a Respawn-style reset because a reset needs a known schema and
ordering between tests, while a new database is empty by construction and lets tests run in parallel.

```csharp
[assembly: AssemblyFixture(typeof(PostgresFixture))]   // one container for the whole test assembly

public sealed class CaseRepositoryTests(PostgresFixture postgres)
{
    [IntegrationFact]
    public async Task Save_NewCase_CanBeReadBack()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = await postgres.CreateDatabaseAsync(nameof(CaseRepositoryTests), ct);
        // apply migrations to database.ConnectionString, then arrange, act, assert
    }
}
```

The superuser password is generated per run (`GeneratedSecret`) and never written anywhere.

### Azure Service Bus emulator

`ServiceBusEmulatorFixture` starts the emulator and the SQL store it needs on a private Docker network, and exposes
`Client` (a shared `ServiceBusClient`) and `ConnectionString`. The emulator cannot create entities at run time, so a
suite declares its topology by overriding `CreateConfig`:

```csharp
public sealed class MonitoringBus : ServiceBusEmulatorFixture
{
    protected override ServiceBusEmulatorConfig CreateConfig() =>
        new ServiceBusEmulatorConfig()
            .WithTopic("observation-recorded", "monitoring", "test-tap")
            .WithMaxDeliveryCount(3);
}
```

**Apple Silicon:** SQL Server images are amd64-only and crash under Docker Desktop when Rosetta is off. On arm64 the
fixture uses Azure SQL Edge (native arm64) as the emulator's store, as found in the messaging spike (ADR-016,
[finding F-1](https://github.com/artemsemdev/CareBridge/blob/6feed9bd14eb5b08ec0d1c00141635d9d5485d38/spikes/messaging/README.md#findings)).
Set `CAREBRIDGE_EMULATOR_SQL_IMAGE` to force an image. CI runs on x64 and uses SQL Server. Start-up takes 10 to 30
seconds, so share one emulator per test assembly and isolate tests by unique message or correlation IDs.

### Aspire distributed application

`AspireAppFixture<TAppHost>` builds and starts an AppHost through `DistributedApplicationTestingBuilder`
(`Aspire.Hosting.Testing`), waits for the resources you name, and stops everything afterwards. `TAppHost` is the
`Projects.<AppHost>` type Aspire generates when a test project references an AppHost project.

```csharp
public sealed class CareBridgeApp : AspireAppFixture<Projects.CareBridge_AppHost>
{
    protected override IEnumerable<string> ResourcesToWaitFor => ["care-management", "monitoring"];
}
```

It applies the arm64 SQL sidecar workaround to the Service Bus emulator by default (`UseArm64SqlSidecar`).
Its self-test starts `tests/BuildingBlocks.Testing.SampleAppHost`, a one-database AppHost that exists only for that.
Aspire 17 resolves its orchestrator (DCP) and dashboard from the Aspire CLI bundle in `~/.aspire/bundle`, so the
Aspire CLI must be installed wherever these tests run.

### Time

Production code takes time only from `TimeProvider`. Tests use `TestClock.Create()`: a `FakeTimeProvider` fixed at
**2026-01-15 09:30 UTC** that moves only when the test moves it.

```csharp
var clock = TestClock.Create();
var task = CareTask.Open("Call patient", dueIn: TimeSpan.FromHours(48), clock);

clock.AdvanceHours(49);          // also AdvanceMinutes, AdvanceDays, AdvanceTo(instant)

task.IsOverdue(clock).ShouldBeTrue();
```

Advancing the clock fires timers and completes `Task.Delay(…, clock)` immediately, so scheduled behavior is tested
without waiting.

### Synthetic data: builders and Object Mothers

All test data is synthetic ([ADR-010](../decisions/010-synthetic-data-only.md), [strategy §8](test-strategy.md#8-synthetic-test-data-policy))
and seeded. `SyntheticData` makes every identity obviously fake: family names start with `Test-`, MRNs look like
`SYN-000123`, e-mail addresses use `example.com`, phone numbers use the fictional `555-01xx` range.

- **Builders** derive from `Builder<TSelf, T>` and are named `A<Type>` / `An<Type>`. `Build()` draws every default
  from a Bogus faker seeded with the builder's seed, so the same builder always builds the same object; a test sets
  only what matters to it:

  ```csharp
  var patient = APatient.Default().WithMrn("SYN-000123").AgedYears(80).Build();
  var many = APatient.WithSeedOf(7).BuildMany(5);   // five different patients, the same five on every run
  ```

  In `Create`, draw all defaults first and apply overrides afterwards, so overriding one value never shifts another.
- **Object Mothers** hold named scenarios: `Patients.HeartFailureStoryPatient()` (the demo story patient, with a
  fixed identity) or `Personas.Cora`. They return builders, so a test can still adjust them.
- Context-specific builders live in a `Builders/` folder of the context's test project; cross-context ones in the
  harness.

### Personas and authentication

`Personas` holds the four ADR-018 personas with stable synthetic subjects:

| Persona | Key | `sub` | `roles` |
|---|---|---|---|
| Cora | `cora` | `synthetic-persona-cora` | `CareCoordinator` |
| Dr. Lee | `dr-lee` | `synthetic-persona-dr-lee` | `Clinician` |
| Omar | `omar` | `synthetic-persona-omar` | `OpsManager` |
| Ava | `ava` | `synthetic-persona-ava` | `Auditor` |

- `persona.ToPrincipal()` gives a `ClaimsPrincipal` with `sub`, `name` and `roles` claims, and `name` / `roles` as
  the name and role claim types, as the services read them.
- The role names and claim types are `Roles` and `CareBridgeClaimTypes` in `CareBridge.BuildingBlocks.Security`
  (they were `CareBridgeRoles` and `CareBridgeClaimTypes` in the Testing block before #50).
  `persona.IsGranted(permission)` answers from `RolePermissions`, the ADR-018 matrix in code.
- **`TestTokenIssuer`** mints real signed JWTs (RS256, `sub`, `name`, `roles`, `azp` `carebridge-bff`) with a key
  generated at test start-up. `CreateInvalidToken(kind, persona, audience)` mints each token the services must refuse
  (`InvalidTokenKind`: another context's audience, wrong issuer, expired, not yet valid, missing or wrong `azp`, RS512,
  HS256, no signature, unknown key); `InvalidTokens.AllKinds` feeds a theory.
- **`UseCareBridgeTestTokens(issuer, audience)`** on a `WebApplicationFactory`'s web host builder is how a secured
  service is tested. It sets the `CareBridge:Security` settings and points the real `JwtBearer` handler, configured by
  `AddCareBridgeSecurity`, at the issuer's key. ADR-018 requires real token validation in tests:

  ```csharp
  protected override void ConfigureWebHost(IWebHostBuilder builder) =>
      builder.UseCareBridgeTestTokens(Tokens, "carebridge-monitoring");

  client.DefaultRequestHeaders.Authorization =
      new("Bearer", Tokens.CreateToken(Personas.Cora, "carebridge-monitoring"));
  ```

- **The authorization-matrix kit** runs a context's matrix: `EndpointAuthorizationMatrix` (method, route, permission),
  `EndpointAuthorizationAudit.AssertCompleteAsync` (the completeness test over `EndpointDataSource`) and
  `AuthorizationMatrixClient` (persona, anonymous and invalid-token assertions through `AuthorizationProbe`, so no
  database is needed). The template's `Security/AuthorizationMatrixTests` shows the whole pattern; see
  [docs/developer/security.md](../developer/security.md#5-the-authorization-matrix-tests).
- There is no fake authentication handler: tests sign in with real tokens from `TestTokenIssuer`, validated by the
  real `JwtBearer` handler (ADR-018 §3, "no mock authentication anywhere").
- `Personas.AllKeysAsTheoryData` feeds persona theories; resolve each key with `Personas.ByKey`.

### Waiting for something asynchronous

Never sleep in a test (`Thread.Sleep`, a fixed `Task.Delay`). In order of preference:

1. Wolverine tracking sessions for messages handled in-process.
2. Advance a `FakeTimeProvider` for anything time-based.
3. `Eventually`, for external systems that offer nothing better (a container's state, a read model fed by the
   emulator):

```csharp
var alert = await Eventually.ReturnsAsync(
    ct => alerts.FindByCaseAsync(caseId, ct),
    found => found is not null,
    timeout: TimeSpan.FromSeconds(30),
    because: "an abnormal SpO2 reading raises an alert",
    cancellationToken: TestContext.Current.CancellationToken);
```

It polls every 100 ms by default, cancels a probe that hangs at the timeout, retries a probe that throws, and fails
with an `EventuallyTimeoutException` that names what it waited for, how long, how many attempts, and the last value
or error.

## 3. Snapshot tests (Verify)

Verify (`Verify.XunitV3`) is used for contracts and large structured outputs ([strategy §5.2](test-strategy.md#52-writing-tests)):

```csharp
[Fact]
public Task ToJson_DefaultFixtureTopology_MatchesSnapshot() => VerifyJson(config.ToJson());
```

The first run writes `<Test>.received.txt` and fails. Review it, then rename it to `<Test>.verified.txt` and commit
it. `*.received.*` is gitignored; `.gitattributes` keeps `*.verified.*` files in UTF-8 with LF line endings. Verify
scrubs GUIDs and dates by default; call `DontScrubGuids()` / `DontScrubDateTimes()` only for values that are
deterministic.

**Version pin:** `Verify.XunitV3` is pinned to **32.0.1**, the last MIT-licensed release. From 33.0 the `Verify`
package ships under the "Open Source Maintenance Fee" terms and fails the build (SponsorCheck error SC021) unless a
sponsorship or exemption property is set. Moving past 32.x is a licensing decision for the repository owner.

## 4. Property-based tests (CsCheck)

Use CsCheck for invariants over generated inputs, with a fixed iteration count:

```csharp
[Fact]
public void Build_SameSeed_BuildsEqualPatients() =>
    Gen.Int.Sample(seed => APatient.WithSeedOf(seed).Build() == APatient.WithSeedOf(seed).Build(), iter: 200);
```

When a property fails, CsCheck prints the seed. Add it as a regression case (`seed: "…"`) next to the property.

## 5. Acceptance-case catalogs

Behaviors from the v0.6 tests that v2 must keep are stored as data in [`tests/AcceptanceCases`](../../tests/AcceptanceCases/README.md):

| Catalog | Cases | Run by |
|---|---|---|
| `caregap/threshold-evaluator` | 19 | `Monitoring.Domain.Tests` (`ThresholdAcceptanceCasesTests`, #70); the legacy runner went at #76 |
| `audit/audit-event-mapper` | 19 | `Audit.Domain.Tests` (`AuditEventMapperAcceptanceCasesTests`, #84); the legacy runner went at #89 |
| `audit/in-memory-audit-store` | 18 | `Audit.Integration.Tests` (`AuditStoreAcceptanceCasesTests`, #84) |
| `audit/audit-event-handler` | 7 | `Audit.Integration.Tests` (`AuditEventHandlerAcceptanceCasesTests`, #84) |
| `task/alert-to-task-mapping` | 6 | `Coordination.Domain.Tests` (`TaskAcceptanceCasesTests`, #77) |
| `task/task-state-transitions` | 12 | `Coordination.Domain.Tests` (`TaskAcceptanceCasesTests`, #77) |
| `appointment/appointment-state-transitions` | 11 | `Coordination.Domain.Tests` (`AppointmentAcceptanceCasesTests`, #78) |

A v2 test loads a catalog with `AcceptanceCaseCatalog.TheoryData<TCase>("caregap/threshold-evaluator")`. Each case
becomes its own test, named after its ID and legacy test. Superseded cases (for example `TE-17`, the legacy weight
rule replaced by the trend rule in #70) are skipped by default. See the catalog README for the file format.

## 6. Conventions checklist

- Names: `Method_State_Expected`; the class is `<Subject>Tests`.
- Arrange, act, assert, separated by blank lines. No `if`, loops or `try/catch` in a test: use a theory.
- One assertion concept per test; group the fields of one outcome with `ShouldSatisfyAllConditions`.
- Use `TestContext.Current.CancellationToken` for every async call.
- No wall clock, no unseeded randomness, no shared mutable data, no order dependency.
- Docker-dependent tests use `[IntegrationFact]` / `[IntegrationTheory]` and live in `*.Integration.Tests`.

## 7. Coverage

```bash
scripts/test-coverage.sh                                   # all suites (integration needs Docker)
scripts/test-coverage.sh --filter "Category!=Integration"  # extra arguments go to dotnet test
```

The script restores the local tools (`.config/dotnet-tools.json`: ReportGenerator), runs
`dotnet test CareBridge.slnx --collect "XPlat Code Coverage" --settings coverage.runsettings`, and writes to
`artifacts/coverage/` (gitignored):

| Path | Content |
|---|---|
| `raw/<run>/coverage.cobertura.xml` | One Cobertura file per test project (coverlet collector) |
| `report/index.html` | HTML report |
| `report/Cobertura.xml` | Merged Cobertura report, for CI summaries (#44) |
| `report/Summary.txt`, `report/SummaryGithub.md` | Text and Markdown summaries |

[`coverage.runsettings`](../../coverage.runsettings) excludes test projects, the test harness, the architecture
fixtures, the sample AppHost, generated code (`**/Migrations/*.cs`, `*.g.cs`, `obj/`) and `Program.cs` composition
roots, as the [strategy §4.2](test-strategy.md#42-coverage-and-mutation-targets) requires. The ≥ 80 % gate on
`*.Domain` projects is enforced in CI since the first domain (#61). Check it locally after the script:

```bash
python3 scripts/ci/domain-coverage-gate.py artifacts/coverage/report/Cobertura.xml
```

It fails when a `*.Domain` project under `src/Contexts` is below 80 % line coverage or missing from the report.

In CI every test job collects coverage the same way through `scripts/ci/run-tests.sh`, and the `coverage` job merges
the results of all jobs with ReportGenerator into its job summary and a `coverage-report` artifact (HTML and
Cobertura). See [CONTRIBUTING.md](../../CONTRIBUTING.md#continuous-integration) for the jobs and how to reproduce them.

Summary from the first run (2026-12-02, when only legacy code was measured, before the first v2 context):

```text
Summary - CareBridge
  Parser: MultiReport (10x Cobertura)
  Assemblies: 8
  Classes: 28
  Line coverage: 45.4%
  Covered lines: 590
  Coverable lines: 1299
  Branch coverage: 55.3% (175 of 316)
  Method coverage: 55.2% (79 of 143)
```

### Mutation testing

Coverage says which lines ran; mutation testing says whether a test would fail if a line changed. Stryker changes the
code one small mutation at a time (`>=` becomes `>`, a condition becomes `true`, a statement disappears) and runs the
tests against each mutant. A mutant that no test fails on has **survived**: the tests do not pin that behavior down.
The gate is a mutation score of at least 60 % on every `*.Domain` project
([strategy §4.5](test-strategy.md#45-mutation-testing)).

```bash
dotnet tool restore                                       # Stryker.NET is a local tool
scripts/ci/run-mutation.sh Monitoring                     # one context; no argument: every *.Domain project
MUTATION_CONCURRENCY=4 scripts/ci/run-mutation.sh         # fewer parallel test runs on a busy machine
python3 scripts/ci/mutation-summary.py artifacts/mutation # the score table
```

Each context's configuration is `tests/<Context>.Domain.Tests/stryker-config.json`; the report to read is
`artifacts/mutation/<Context>.Domain/reports/mutation-report.html`, which shows every surviving mutant in its source.

Stryker.NET runs the tests through its Microsoft Testing Platform runner. Under VSTest an xUnit v3 project runs its
tests in a child process, where Stryker cannot switch mutants on (every mutant would survive), so the builds that
`run-mutation.sh` starts set `CareBridgeMutationTesting=true`, and `tests/Directory.Build.targets` then swaps the
`*.Domain.Tests` projects from `xunit.v3.mtp-off` to `xunit.v3.mtp-v2` with the MTP command line. The swapped package
graph is written to `obj/packages.mutation.lock.json`; the committed lock files and `dotnet test` are unaffected.

When a mutant survives, read it as a question about the tests: is the behavior it changes something the domain
promises (then add the assertion or the case that pins it down), or is it equivalent, unreachable or cosmetic (an
exception message, a `ToString`)? Do not write a test only to kill a mutant; a test that asserts nothing a reader
cares about raises the score without making the suite better.

In the SPA, `pnpm test:mutation` runs StrykerJS on `src/features` (`MUTATION_FEATURE=<feature>` for one feature
folder), with the Vitest runner on the `unit` project; the score is a reported trend, not a gate. StrykerJS runs the
tests in a copy of `src/Frontend` (`.stryker-tmp/sandbox-*`), so a test that reads a file outside the SPA, such as a
contract under `contracts/` or a context's README, takes its path from `repoPath("contracts/...")`
(`src/test/repo-path.ts`), never from a path relative to the working directory: `../../contracts` would point into
`src/Frontend` in the sandbox.

## 8. Frontend tests (the v2 SPA)

The v2 SPA in `src/Frontend` is tested with **Vitest 5** in **jsdom**, **React Testing Library**,
**user-event**, **jest-dom** matchers, **MSW** for the API and **axe-core** for accessibility
([#55](https://github.com/artemsemdev/CareBridge/issues/55)), and through **Storybook**: every story is an
interaction and axe test in Chromium, and the stories tagged `visual` have screenshot baselines
([#52](https://github.com/artemsemdev/CareBridge/issues/52), see [Stories and visual tests](#stories-and-visual-tests)).
Run everything from `src/Frontend`:

```bash
pnpm test             # every unit and component test once (the Vitest "unit" project, jsdom)
pnpm test:watch       # watch mode: re-runs the tests affected by each change
pnpm test:coverage    # every unit and component test with V8 coverage and the coverage gates, as CI runs it
pnpm exec vitest run --project unit src/app/App.test.tsx   # one file
pnpm test:storybook   # every story in Chromium, light and dark: render, play function, axe
pnpm build-storybook && pnpm test:visual   # the visual regression tests, in the Playwright container
```

Vitest also runs the tests of the build scripts (`scripts/**/*.test.ts`, the API client generator, in the Node
environment). `pnpm test:coverage` writes `coverage/` (gitignored): `lcov-report/index.html` (HTML), `lcov.info` and
`coverage-summary.json`. `node scripts/coverage-summary.ts` prints the Markdown table that CI shows.

### How the tests run

- `vitest.config.ts` reuses `vite.config.ts`, so the tests compile the components as the app does: the React
  Compiler, Tailwind CSS and the `@/` alias included.
- **jsdom, not happy-dom:** jsdom is the DOM that React Testing Library, user-event and axe-core are developed and
  tested against, and it is the more complete implementation of the standards; happy-dom is faster but has gaps that
  axe-core and user-event run into. Neither has layout or paint: what depends on them (color contrast, screenshots)
  is checked in a real browser by Storybook and Playwright (#52, #56).
- Tests import `describe`, `it`, `expect` and `vi` from `vitest` explicitly; there are no globals. That keeps the
  type-aware ESLint rules accurate and makes every dependency of a test visible.
- `src/test/setup.ts` runs before every test file: it adds the jest-dom matchers (`toBeVisible`, `toHaveAttribute`,
  ...) and `toHaveNoViolations`, starts the MSW server, and after every test unmounts what was rendered and resets
  the MSW handlers. Mocks, stubbed globals and environment variables are restored after every test
  (`restoreMocks`, `unstubGlobals`, `unstubEnvs`).
- Tests are type-checked by `tsconfig.test.json` (`pnpm typecheck`), apart from the app code, so the test-only types
  never reach the app.

### Where tests go

A test sits next to the file it tests and is named after it: `CaseList.tsx` → `CaseList.test.tsx`, `useCase.ts` →
`useCase.test.ts`. The shared test utilities live in `src/test` and are imported from `@/test`:

| Utility | Use it for |
|---|---|
| `renderWithProviders(ui)` | Rendering a component inside `AppProviders`, with a fresh query cache per call. It has no router. Returns React Testing Library's result plus `user`, a user-event instance, and `queryClient`. |
| `renderRoute(path, { user })` (`@/test/router`) | Rendering the whole app (router, shell, routes) at `path` on a memory history, signed in as a persona or anonymous. For pages, guards and anything that uses the router; see [Router tests](#router-tests). Imported from `@/test/router`, not `@/test`, because it loads every route. |
| `createQueryWrapper()`, `createTestQueryClient()` | Testing a hook with `renderHook(() => useQuery(...), { wrapper: createQueryWrapper() })`. The test cache has the app's defaults but no retries, so an error state shows at once. |
| `server` | The MSW server. `server.use(handler)` changes the API for one test. |
| `axe(element, options?)` | Runs axe-core on a rendered element; assert with `expect(results).toHaveNoViolations()`. |
| `stubMatchMedia()`, `stubLayoutApis()` (`@/shared/testing/browser-apis`) | Components built on Radix UI or cmdk (menus, dialogs, the sidebar, the command palette) and the router call `matchMedia`, `ResizeObserver`, `scrollIntoView` and `scrollTo`, which jsdom lacks. Call both in a `beforeEach` (`renderRoute` calls them itself); `stubMatchMedia(query => ...)` returns `setMatches` to simulate a change of the system theme or the viewport. |
| `stubLocationAssign()` (`@/shared/testing/browser-apis`) | Checking a full browser navigation (the sign-in and sign-out redirects): replaces `window.location` for the test and returns the `assign` mock. jsdom cannot navigate, and its `location` cannot be spied on. |
| `sessionHandler(user)`, `logoutHandler(url)` (`@/shared/auth/testing/bff-session`) | The BFF's `GET /bff/user` (a persona, or `null` for the `401` of an anonymous visitor) and `POST /bff/logout`, for `server.use(...)`. Both reject a request without `X-CSRF: 1`. By default every test is anonymous. |

### Writing a component test

Query the way a user finds things: by role and accessible name (`getByRole`, `getByLabelText`), then by text.
`data-testid` is a last resort ([strategy §5.2](test-strategy.md#52-writing-tests)). Drive the component with the
`user` that `renderWithProviders` returns, and wait with `findBy*` or `waitFor`, never with a timer.

```tsx
import { screen } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { describe, expect, it } from "vitest";
import { axe, renderWithProviders, server } from "@/test";
import { CaseList } from "./CaseList";

describe("CaseList", () => {
  it("shows an empty state when there are no cases", async () => {
    server.use(http.get("/api/care-management/v1/cases", () => HttpResponse.json({ items: [] })));

    renderWithProviders(<CaseList />);

    expect(await screen.findByText("No cases yet")).toBeVisible();
  });

  it("has no axe violations", async () => {
    // No server.use here: the default handlers (src/test/msw/handlers.ts) answer GET /api/care-management/v1/cases.
    const { container } = renderWithProviders(<CaseList />);

    expect(await axe(container)).toHaveNoViolations();
  });
});
```

(`CaseList` is an illustration; the first feature screens arrive in M3.) `src/shared/layout/AppShell.test.tsx` and the
self-tests in `src/test` are working examples today. A component that uses the router is tested through its route
instead (next section).

### Router tests

Pages, route guards, search params and the shell's navigation are tested through the real router, routes and shell
(#54): `renderRoute(path, { user })` from `@/test/router` creates the app's router on a **memory history** at `path`
(query string included), signs `user` in through the `/bff/user` MSW handler (anonymous without it) and renders
`App`. The router loads asynchronously, so wait for the page with `findBy*`. It returns the `router`
(`router.state.location`, `router.history.back()`), its `queryClient` and `user`.

```tsx
import { screen, waitFor } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { stubLocationAssign } from "@/shared/testing/browser-apis";
import { renderRoute } from "@/test/router";

describe("/cases", () => {
  it("restores the filters from the address", async () => {
    renderRoute("/cases?status=onHold&patientRef=PT-9000", { user: demoPersonas.cora });

    expect(await screen.findByRole("heading", { level: 1, name: "Cases" })).toBeVisible();
    expect(screen.getByRole("button", { name: "On hold" })).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByLabelText("Patient reference")).toHaveValue("PT-9000");
  });

  it("sends an anonymous visitor to the sign-in, back to the same address", async () => {
    const assign = stubLocationAssign();

    renderRoute("/cases?status=active");

    await waitFor(() => {
      expect(assign).toHaveBeenCalledWith("/bff/login?returnUrl=%2Fcases%3Fstatus%3Dactive");
    });
  });

  it("shows the 403 page to a persona without the permission", async () => {
    renderRoute("/cases", { user: demoPersonas.ava });

    expect(
      await screen.findByRole("heading", { name: "You do not have access to this page" }),
    ).toBeVisible();
  });
});
```

- **Redirects out of the SPA** (`/bff/login`, the logout URL) are full browser navigations through
  `window.location.assign`: stub it with `stubLocationAssign()` and assert the URL. Never let a test call the real
  one.
- **Search params:** test the feature's schema on its own (`caseListSearchSchema.parse(...)`: valid values, fallbacks
  for invalid ones), and the page through `renderRoute` with the params in the path; after a click, assert
  `router.state.location.href`.
- **A query that fails with `401`** goes through the router's query client: `await
  queryClient.query(options).catch(...)` with a `401` handler, then assert the sign-in redirect.
- **Error and not-found components** render through `renderRoute` (an unknown path, a failing `/bff/user`), or, for a
  component on its own, through a one-route router (`createRouter` with `createMemoryHistory`), as in
  `src/app/routing/route-states.test.tsx`.
- The working examples: `src/app/routing/guards.test.tsx` (every persona against every screen),
  `RootLayout.test.tsx` (navigation per persona, sign-in, sign-out, session expiry), `route-states.test.tsx` and
  `src/features/care-management/cases/CaseListPage.test.tsx` (search params).

### Mocking the API with MSW

- MSW intercepts `fetch` at the network level, so the component's real API code runs. Mock the BFF with relative
  paths (`/api/...`), as the SPA calls it from its own origin.
- **A request no handler answers fails the test** (`onUnhandledFrame: "error"`, MSW 3's name for MSW 2's
  `onUnhandledRequest`): the request rejects and MSW logs the method and URL. Add a handler; never let a test reach
  the network.
- **Default handlers** are listed in `src/test/msw/handlers.ts`, the handlers every test starts with: the BFF's
  `/bff/user` (anonymous) and `/bff/logout`, then the features' and the generated ones. A feature keeps
  its handlers and their synthetic data factories in its `testing/` folder (`src/features/<context>/testing/`), which
  holds test-only code: it is type-checked with the tests and excluded from coverage. The feature adds its handlers
  to that list, before the generated ones (MSW answers with the first match).
- **Generated handlers.** `pnpm api:generate` writes one MSW handler per operation of every context in
  `openapi.config.ts` (`src/shared/api/generated/testing/<context>.handlers.ts`, #53) and the list registers them
  last. Each answers on the BFF route (`/api/<context>/...`) with the operation's success response, whose body is the
  OpenAPI example, or a deterministic value derived from the schema when the document has none. The bodies are
  exported as `<context>Examples` (keyed by `operationId`) for assertions, and each one is type-checked against the
  generated response type. Like the BFF, the handlers answer `401` when the request lacks `X-CSRF: 1`, so a test that
  passes through them also shows that the client sent it. `pnpm api:check` keeps them in sync with the documents.
- **Error answers** go through `server.use(...)` with `problemResponse(status, problem)` from
  `@/shared/api/testing/bff`, which writes `application/problem+json` like the services:

  ```ts
  server.use(
    http.get("/api/care-management/v1/cases/:id", () =>
      problemResponse(404, { title: "Not Found", detail: "Case 42 does not exist." }),
    ),
  );
  ```

  `src/shared/api/examples/sample-context/example-items.test.tsx` shows queries, mutations and a validation error
  tested this way.
- **Per-test changes** go through `server.use(...)` in the test; the setup resets them after every test, so tests do
  not depend on each other.
- Test data is synthetic, like everywhere else ([strategy §8](test-strategy.md#8-synthetic-test-data-policy)).

### Accessibility checks

Every component test file that renders UI includes an axe check. `toHaveNoViolations` fails on any violation, whatever
its impact, and the message lists each rule, its help link and the offending elements. `color-contrast` is off in
jsdom, which cannot compute colors; the Storybook tests run axe with it in Chromium, in both themes (and the
Playwright tests of #56 will on whole pages). If a rule does not
apply to a component rendered on its own (for example `region` for a component outside any landmark), turn it off for
that call only and say why in a comment:

```ts
// Rendered on its own, outside the page's landmarks.
expect(await axe(container, { rules: { region: { enabled: false } } })).toHaveNoViolations();
```

### Stories and visual tests

A shared component gets a story next to it (`Button.tsx` → `button.stories.tsx`, `AppShell.stories.tsx`), written in
CSF 3 with `satisfies Meta<typeof Component>`. Every story is a test (`pnpm test:storybook`, the `storybook` and
`storybook-dark` Vitest projects): it fails when the story throws, when its `play` function fails, or when axe
reports any violation, `color-contrast` included, in the light or the dark theme.

- **Interaction tests** go in `play`. Use the `canvas` and `userEvent` it receives and `expect` from `storybook/test`;
  query by role and name as in component tests. Menus, dialogs and toasts render in a portal outside the canvas:
  find them with `screen`. Wait for animated content with `findBy*` or `waitFor`, and before the story ends wait for
  a closing menu or dialog to be gone, or axe sees its half-hidden content.

  ```tsx
  export const SignOut: Story = {
    args: { onSignOut: fn() },
    play: async ({ canvas, userEvent, args }) => {
      await userEvent.click(canvas.getByRole("button", { name: "Cora Care coordinator" }));
      await userEvent.click(await screen.findByRole("menuitem", { name: "Sign out" }));
      await expect(args.onSignOut).toHaveBeenCalledOnce();
    },
  };
  ```

- **Personas.** Stories of screens use the demo personas (`demoPersonas.cora`, `.drLee`, `.omar`, `.ava` from
  `@/shared/auth/demo-personas`), shaped like `/bff/user`, with the ADR-018 permissions of their role. The app itself
  never uses them: it reads the user from the BFF.
- **Router.** A component that renders a `Link` or reads the location needs a router: add the decorator
  `withRouter(path)` from `.storybook/router.tsx` (`ForbiddenPage.stories.tsx`). It renders the story at `path`, without
  the app's routes.
- **Empty and error states.** A component that shows data (a table, a list, cards, a chart) has an `Empty` and an
  `Error` story, from the existing fixtures. Where the component renders the state itself, the story sets its props
  (`AppointmentList` with no appointments, `NotificationPanel` with an `error`). Where the page renders it in the
  component's place, the story renders what the page renders: the feature's empty part (`CaseListEmpty`,
  `TaskQueueEmpty`, `AlertQueueEmpty`), the dashboard's `SectionState`, or `FailedRequest` from
  `.storybook/request-states.tsx`, the problem details of a synthetic 503 with "Try again", as the pages show a
  failed request.
- **Accessibility exceptions** are per story and need a reason: `parameters: { a11y: { config: { rules: [{ id:
  "region", enabled: false }] } } }` with a comment. Never set `a11y.test` to `"todo"` or `"off"` to get a story green.
- **Visual baselines.** Tag a story `tags: ["visual"]` to give it a screenshot baseline in both themes
  (`tests/visual/__screenshots__`). Keep the set small, one story per component family or shell state, and make the
  story deterministic: synthetic data, no dates relative to today, no random values, animations finished in `play`.
  After an intended change, update the baselines with `pnpm test:visual:update` on Apple silicon, or from the
  `visual-baselines` artifact of a failed `web-visual` CI run, and review every image before committing it
  ([src/Frontend/README.md, "Visual regression tests"](../../src/Frontend/README.md#visual-regression-tests)).
- A failed Storybook test in CI shows the story's name and the failed assertion or axe rule; run
  `pnpm storybook` and open the story's Accessibility and Interactions panels to see it.

### Coverage gates

| Scope | Gate | Where |
|---|---|---|
| `src/features/**` | ≥ 70 % lines ([ADR-019](../decisions/019-test-strategy-and-quality-gates.md)) | `coverage-thresholds.ts`, enforced by Vitest |
| All of `src` | ≥ 60 % lines (floor) | same |

- Every file under `src` counts, including files no test imports (they count as 0 %). Excluded: `src/main.tsx`, the
  tests, `src/test`, the `testing/` folders, stories, type-only files, the generated API client
  (`src/shared/api/generated`) and the generated route tree (`src/routeTree.gen.ts`); the route files count.
- The `src/features` gate is active since the first feature file (the case list skeleton of #54,
  `src/features/care-management`).
- Branch coverage is measured on the compiled components and includes the React Compiler's memoization branches, so
  it reads lower than the source suggests; the gates use lines.
- In CI the `web` job fails when a gate is missed, writes the summary to its job summary and uploads `web-coverage`.
  On pull requests from branches of this repository, `web-coverage-comment` posts the same summary as a comment and
  updates it on every push ([CI/CD Pipeline](../deployment/ci-cd.md#test-results-and-coverage)).

### Pre-commit

The lefthook `test-web` job runs `vitest related --run --project unit` on the staged TypeScript files of
`src/Frontend`: the unit tests that import them, directly or not. The Storybook and visual tests run in CI. It is skipped, with a message, until `pnpm install` has created `node_modules`.

## 9. End-to-end tests (Playwright)

The end-to-end tests ([#56](https://github.com/artemsemdev/CareBridge/issues/56), test strategy layers 11 and 12) live in
[`tests/e2e`](../../tests/e2e/README.md), a pnpm project of its own: Playwright in Chromium against the running
system, signing in through the real Keycloak login page. The README there is the full guide; the essentials:

```bash
dotnet build CareBridge.slnx     # the global setup runs the built AppHost
cd tests/e2e
pnpm install && pnpm exec playwright install chromium
pnpm test:smoke                  # @smoke, the pull request gate; `pnpm test` runs everything
```

- **The system under test.** Without `E2E_BASE_URL`, the global setup starts the AppHost with throwaway containers and passwords generated for the run, waits until a sign-in can work and
  stops it afterwards, checking that no container is left. With `E2E_BASE_URL` it tests a running environment (your
  own `aspire run`, or a deployment) and needs the persona passwords in `E2E_PASSWORD_<PERSONA>`.
- **Personas.** `test.use({ persona: "cora" })` starts the browser with Cora's session, which the setup project saved
  once per run. Tests that end a session, and every `@smoke` test, sign in through the form with
  `signInFromHome(shell, keycloak, persona)` instead. The navigation each persona must see is in
  `tests/e2e/support/expected-navigation.json`; the SPA's `navigation.test.ts` keeps it in step with `navigation.ts`.
- **Page objects** (`support/pages`) hold the locators (roles and accessible names) and assertions; tests read as
  steps. Import `test` and `expect` from `support/fixtures.ts`.
- **Accessibility.** Each page object method that waits for a page runs the axe check: serious or critical WCAG 2.2 A/AA
  violations fail the test, and every violation is attached to the report.
- **Data.** A test seeds what it reads through the `seed` fixture: the BFF's API with the persona's session and
  `X-CSRF: 1`. The first seeders arrive with the first context API (M3).
- **Journeys.** The five core journeys of the demo (#90) are in `tests/e2e/tests/journeys`, one spec each, across the
  contexts and personas; a focused spec per screen stays in its context's folder. A persona who works in a browser next
  to the test's own takes `pageAs` (README, "Several personas").
- **Tags.** `@smoke` for the few tests every pull request runs (at most three minutes in total), `@quarantine` for a
  quarantined flaky test (test strategy §6). Everything else runs in the on-demand full suite (`e2e-full.yml`).
- **Failures.** The HTML report (`pnpm report`), and per failed test a trace, a video and a screenshot in
  `test-results/`; `results/aspire.log` has every resource's output. CI uploads all three folders as the `e2e-smoke`
  or `e2e-full` artifact.
