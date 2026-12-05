# CareBridge v2 Test Strategy

| | |
|---|---|
| **Status** | Active. Decision recorded in [ADR-019](../decisions/019-test-strategy-and-quality-gates.md) |
| **Date** | 2026-12-02 |
| **Applies to** | All v2 code: services, building blocks, BFF, SPA, infrastructure and tools. Legacy v0.6 code was excluded and is deleted since #89 (see [Legacy test migration](#9-legacy-test-migration)). |
| **Owner** | Maintainer. Changes to this document go through a PR, like code. |

This document explains how CareBridge v2 is tested: which test types exist, which tools they use, where they live, when they run, and what has to be true for a change to merge, release or deploy. Implementation issues reference it under **"Test requirements"**, and the [Definition of Done](#10-definition-of-done-test-checklist) links back here.

Paths below follow the v2 solution layout from [#36](https://github.com/artemsemdev/CareBridge/issues/36) (`src/Contexts/<Context>/…`, `src/Frontend`, `tests/…`). If that layout changes, this document is updated in the same PR.

---

## 1. Principles

1. **Test behavior, not implementation.** Tests use the public surface of the unit under test: aggregate methods, HTTP endpoints, published events and what the user sees. They do not assert on private methods, call counts on internal collaborators or CSS class names. A refactor that keeps behavior the same should not break a test.
2. **Fast feedback first.** Push every check as low in the pyramid as it can go. A rule is tested in the domain in milliseconds, not through the browser. The PR workflow must finish in **under 12 minutes** (#44).
3. **Deterministic.** The same commit gives the same result every time. There is no wall-clock time, no sleeps, no random values without a seed, no shared mutable data and no order dependency.
4. **Independent.** Each test arranges its own data, can run alone or in parallel, and leaves nothing behind that another test depends on.
5. **Real where it matters.** Persistence and messaging are tested against real PostgreSQL and the Service Bus emulator, never against in-memory substitutes ([ADR-019](../decisions/019-test-strategy-and-quality-gates.md) §4). Only true external boundaries are faked: the identity provider in component tests, email delivery, and the BFF API in SPA component tests through MSW.
6. **Every claim has a test.** If the docs say "no event loss", "append-only" or "WCAG 2.2 AA", a named suite must fail when that stops being true.
7. **Synthetic data only.** No real PHI and no real credentials, ever ([§8](#8-synthetic-test-data-policy)).

## 2. Test pyramid

```mermaid
flowchart TB
    subgraph P5["Production signals · continuous"]
        SM["Synthetic monitoring · SLO burn-rate alerts"]
    end
    subgraph P4["System · on demand / pre-release / post-deploy"]
        E2E["E2E journeys (Playwright)"]
        SMOKE["Post-deploy smoke"]
        PERF["Performance (k6)"]
        CHAOS["Resilience / chaos"]
        DAST["DAST (ZAP)"]
    end
    subgraph P3["Integration · PR (Docker)"]
        MSG["Messaging (Wolverine + Service Bus emulator)"]
        MIG["Migrations (Testcontainers)"]
        SYS["Cross-context (Aspire.Hosting.Testing)"]
    end
    subgraph P2["Component · PR"]
        API["API / component (WebApplicationFactory)"]
        AUTHZ["Authorization matrix"]
        CONTRACT["Contract snapshots (Verify)"]
        FE["SPA components (Vitest + RTL + MSW)"]
        VIS["Visual + a11y (Storybook, axe)"]
    end
    subgraph P1["Unit · PR + local, milliseconds"]
        UNIT["Domain unit (xUnit v3)"]
        PROP["Property-based (CsCheck)"]
        ARCH["Architecture (ArchUnitNET)"]
        FEU["SPA hooks / utils (Vitest)"]
    end
    P5 --- P4 --- P3 --- P2 --- P1
```

From bottom to top, each layer has fewer tests, each test is slower and costs more to maintain, and confidence in the whole system goes up. Mutation testing (on demand and before each release) and static security scanning (every PR) run across the layers and measure the quality of the pyramid itself.

A rough target for test counts: unit + property ≫ component/API > integration > E2E. E2E covers **five core journeys** (#90), not every edge case. Edge cases belong in domain and component tests.

## 3. Test-type matrix

Legend for **When**:
- **pre-commit:** lefthook, locally (#47).
- **PR:** required check on every pull request and on every push to `master`.
- **PR (paths):** runs only when matching paths change.
- **on demand:** manual `workflow_dispatch` run (for example before a release). CareBridge is a portfolio demo, so the full suites have no nightly or daily schedule; the weekly security scans below are the only scheduled runs.
- **weekly:** scheduled run on `master` (security scanning only).
- **pre-release:** runs before a milestone pre-release or `v2.0.0` is cut.
- **post-deploy:** runs after every deployment to an environment.
- **continuous:** runs against the live demo.

| # | Test type | Purpose: what it proves | Tooling | Location | When | Gate / pass criteria | Introduced by |
|---|---|---|---|---|---|---|---|
| 1 | **Unit (domain)** | Aggregates, state machines, value objects and rules behave correctly. Invalid transitions are rejected. | xUnit v3, Shouldly, builders, `FakeTimeProvider` | `tests/<Context>.Domain.Tests` | PR, local | All green. **≥ 80 % line coverage** per `*.Domain` project. | #43 (harness), #61 (first domain) |
| 2 | **Property-based** | Invariants hold for generated inputs: severity is monotonic, in-range values never alert, state machines never reach illegal states, cursors round-trip, generator output is valid. | CsCheck (on xUnit v3) | `tests/<Context>.Domain.Tests`, `tests/BuildingBlocks.*.Tests`, `tests/SyntheticData.Tests` | PR | All green, with a fixed iteration count. A failing seed is added as a regression case. | #43, #41 (cursor), #70 (rules), #113 (generator) |
| 3 | **Component / API** | Endpoints validate input, return RFC 9457 ProblemDetails with `traceId`, return 409 on invalid transitions, paginate, honor `Idempotency-Key` and persist correctly. | `WebApplicationFactory`, Testcontainers PostgreSQL, test JWT issuer, Shouldly, Verify | `tests/<Context>.Api.Tests` | PR | All green. Every endpoint has at least one happy-path and one error-path test. | #41 (harness), #43, #63 (first context API) |
| 4 | **Messaging integration** | The outbox commits atomically with the aggregate, the inbox de-duplicates, retries end in the DLQ after 3 attempts, scheduled delivery works, `traceparent` propagates, and cross-context flows complete. | Wolverine tracking sessions (`TrackActivity`, `InvokeMessageAndWaitAsync`), Azure Service Bus emulator, Testcontainers, Aspire.Hosting.Testing | `tests/<Context>.Integration.Tests`; cross-context flows in `tests/System.Tests` | PR | All green. No sleeps: completion is awaited through tracking. | #39, #43, #65, #79 |
| 5 | **Migration** | All migrations apply to an empty database, re-applying them is a no-op, the model snapshot has no pending changes, and least-privilege roles are enforced (for example, the audit role cannot `UPDATE` or `DELETE`). | Testcontainers PostgreSQL, EF Core migrations / migration bundles | `tests/<Context>.Integration.Tests` | PR | All green. A pending model change fails the build. | #38, #84 (append-only role) |
| 6 | **Contract** | No breaking API or event change ships without a version bump. Snapshots cover OpenAPI documents and JSON Schemas for every integration event (`contracts/events/*.schema.json`). | Verify snapshots, a schema compatibility check in CI | `tests/Contracts.Tests` (events), `tests/<Context>.Api.Tests` (OpenAPI) | PR | Snapshot matches, or the PR includes the accepted `.verified` change. A breaking change without a new version or type name fails. | #40 (events), #41 (OpenAPI) |
| 7 | **Architecture** | Domain projects do not reference infrastructure or ASP.NET, contexts never reference each other, and only `Contracts` is shared. | ArchUnitNET (`TngTech.ArchUnitNET.xUnitV3`) | `tests/Architecture.Tests` | PR | All rules green. A deliberate violation must fail (#36 AC). | #36 |
| 8 | **Authorization matrix** | Every endpoint enforces the documented RBAC for every persona, including anonymous. A new endpoint without a matrix entry fails. | xUnit v3 theories over persona × endpoint data, endpoint enumeration via `EndpointDataSource`, `WebApplicationFactory` | `tests/<Context>.Api.Tests/Security` (kit in `CareBridge.BuildingBlocks.Testing/Auth`) | PR | 100 % of endpoints covered. Allowed → 2xx/4xx business result; denied → 401/403. Never quarantined. | #50 |
| 9 | **Frontend unit / component** | Components, hooks, forms (Zod schemas), error and empty states, ProblemDetails rendering and role-gated UI behave correctly. | Vitest 5 (jsdom), React Testing Library, `@testing-library/user-event`, `@testing-library/jest-dom`, MSW | `src/Frontend/src/**/*.test.ts(x)` (co-located); shared utilities in `src/Frontend/src/test` | pre-commit (`vitest related` on staged files), PR (`web` job) | All green. **≥ 70 % line coverage on `src/features`**, ≥ 60 % on all of `src` (Vitest `coverage.thresholds`, `src/Frontend/coverage-thresholds.ts`). | #55 |
| 10 | **Storybook and visual regression** | Shared design-system components, the app shell (per persona) and key screens render, behave and stay accessible in Chromium, and do not change appearance unintentionally, in light and dark themes. | Storybook 10 stories run as tests by `@storybook/addon-vitest` (Vitest browser mode, Playwright Chromium: render, `play` interaction tests, axe); Playwright screenshot comparison (`toHaveScreenshot`) of the stories tagged `visual`, in the official Playwright container (`linux/arm64`) against the static Storybook | `src/Frontend/src/**/*.stories.tsx` (next to the components), `src/Frontend/tests/visual` (spec and committed baselines in `__screenshots__`) | PR (`web` job: the stories in both themes; `web-visual` job on an arm64 runner: the screenshots) | Every story renders and passes its `play` function with zero axe violations, `color-contrast` included, in both themes. Screenshots match their baselines with **0 differing pixels**. Baselines are updated only in the PR that changes the UI, and reviewed there. | #52, #55, #112 |
| 11 | **Accessibility** | WCAG 2.2 AA ([audit and conformance statement](../accessibility.md)): automated checks on components, stories and every visited route, plus a manual screen-reader audit. | axe-core in component tests (`axe()` and `toHaveNoViolations` in `src/Frontend/src/test/axe.ts`), axe in Storybook, Playwright against the static Storybook (`src/Frontend/tests/a11y`: reflow at 320 and 640 px with axe, keyboard walks with focus visibility, obscuring and traps, reduced motion, ARIA snapshots), `@axe-core/playwright` and reflow in `tests/e2e`, manual checklist (VoiceOver, NVDA, 200 % zoom, forced colors) | Component tests, stories, `src/Frontend/tests/a11y`, `tests/e2e` | PR (automated: `web` and `web-visual` jobs), pre-release (manual audit) | **Zero** axe violations at `serious` or `critical` impact in E2E, zero in total in component tests, stories and `tests/a11y`; no page-level horizontal scroll at 320 px; an opaque, unobscured focus indicator at every Tab stop; ARIA snapshots match. Manual checklist complete before `v2.0.0`. | #55, #56, #94 |
| 12 | **End-to-end** | The five core demo journeys work for each persona through the real BFF, OIDC and services. | Playwright (`@playwright/test`) against the Aspire AppHost, persona storage-state fixtures, page objects, an axe scan of every visited page (`@axe-core/playwright`) | `tests/e2e` ([README](../../tests/e2e/README.md)); the journeys in `tests/e2e/tests/journeys` | PR (`@smoke` subset, ≤ 3 min: `e2e-smoke` job), on demand and before each release (full, against the Aspire AppHost: `e2e-full.yml`, manual dispatch; there is no `dev` environment) | All green. Flake rate **< 2 %** over two weeks of `e2e-full` runs (#90; measured as [§6](#6-flaky-test-policy) describes). **Status:** the harness (#56): the global setup starts the AppHost, the setup project saves each persona's session, and the smoke tests sign every persona in through Keycloak (navigation, a 403 screen, sign-out) and follow a deep link through the sign-in. The five journeys (#90), each one spec across the contexts with its own data: intake → plan activated (`@smoke`), abnormal observation → alert → task → resolved (Cora and Dr. Lee), missed milestone → task → milestone satisfied, appointment no-show (Cora's notification in her notification center, #269, then the timeline and the audit trail), and the auditor verifying the chain and exporting a case's trail. | #56 (harness), #90 (journeys) |
| 13 | **Post-deploy smoke** | A deployed environment works: health endpoints, login per persona and one read path per context. | Playwright `@smoke` against the environment URL (`E2E_BASE_URL`, sign-in through Entra External ID with `E2E_IDENTITY_PROVIDER=entra`), HTTP health probes (`/health/live`, `/health/ready`), the platform's revision health | `tests/e2e` (`@smoke`), `.github/workflows/deploy.yml`, `scripts/azure/post-deploy-smoke.sh` | post-deploy | Must pass before a revision is promoted. A failure triggers **automatic rollback** (#59). | #59 |
| 14 | **Performance / load** | Throughput and latency budgets hold under realistic synthetic load. | k6 (thresholds as budgets), OpenTelemetry server spans and traces from the Aspire dashboard for analysis | `tests/performance` ([README](../../tests/performance/README.md)) | on demand and on PRs that change the performance tests (Aspire on a GitHub-hosted runner, [`performance.yml`](../../.github/workflows/performance.yml)); no schedule, no deployed environment | k6 thresholds pass ([§4.3](#43-performance-budgets)). A failed threshold fails the run. Results are kept as artifacts for trends (90 days). | #91 |
| 15 | **Resilience / chaos** | No event loss and graceful degradation during a broker outage, a PostgreSQL restart, a slow downstream behind the BFF circuit breaker and a poison message. DLQ replay works. | Polly chaos strategies (`AddChaosLatency`, `AddChaosFault`, `AddChaosOutcome`) toggled by `Chaos:*` (Testing and Development only), PostgreSQL stop/start and TCP proxies cut and restored on Testcontainers | `tests/Resilience.Tests` (broker outage, PostgreSQL restart, poison message and replay with `tools/DeadLetters`); `tests/Bff.Tests/ContextResilienceTests.cs` (slow downstream behind the BFF circuit breaker, no Docker) | PR: the `resilience-tests` job (`scripts/ci/run-tests.sh resilience`); the BFF scenario in `unit-tests` | Zero lost or duplicated business effects in every scenario. The DLQ runbook is verified by following it. | #39, #92 |
| 16 | **Security: SAST / SCA / secrets / containers / DAST** | No known-vulnerable dependencies, no secrets, no high or critical code or container findings, and no exploitable web misconfiguration. | CodeQL (C#, TypeScript, Actions), `actions/dependency-review-action`, gitleaks, Trivy (filesystem + images), OWASP ZAP baseline (authenticated), Dependabot, OpenSSF Scorecard | `.github/workflows/`, `.gitleaks.toml`, `trivy.yaml`, `.trivyignore.yaml`, `.zap/`, `tests/e2e/scripts/zap-scan.ts` | pre-commit (gitleaks), PR (CodeQL, dependency review, gitleaks, Trivy fs), image build (Trivy images, #58), on demand and pre-release (ZAP), weekly (scheduled CodeQL and Trivy fs, Scorecard) | **No open high/critical findings.** Dependency review fails on high. Anything risk-accepted is documented with an expiry date. | #45, #47, #58, #93 |
| 17 | **Mutation** | The tests actually detect behavior changes in the domain and feature logic. | Stryker.NET (`*.Domain`, its Microsoft Testing Platform runner), StrykerJS (`src/features`, Vitest runner) | `tests/<Context>.Domain.Tests/stryker-config.json`, `src/Frontend/stryker.config.js`, `scripts/ci/run-mutation.sh`, `.github/workflows/mutation.yml` ([§4.5](#45-mutation-testing)) | on demand, PR (paths: the mutation set-up), pre-release | Domain mutation score **≥ 60 %** per project (Stryker `thresholds.break`). StrykerJS is reported as a trend. The HTML reports are kept as artifacts. | #95 |
| 18 | **Synthetic monitoring** | The public demo is up and answering from outside Azure. | Azure Monitor (Application Insights) **standard availability test**, SLO burn-rate alerts | `infra/azure` (Bicep, generated by the AppHost) | continuous | Availability SLO 99.5 % (demo hours). Alerts route to email. | #96 |

Supporting quality checks that are not test types but are part of the gates: `TreatWarningsAsErrors` with analyzers, `dotnet format --verify-no-changes`, ESLint, Prettier, `tsc --noEmit`, commitlint, OpenAPI document generation, SBOM and provenance attestations (#35, #44, #47, #58).

## 4. Quality gates per pipeline stage

### 4.1 Gates

| Stage | Trigger | Must pass (blocking) | Reported (non-blocking) |
|---|---|---|---|
| **Pre-commit** (lefthook, #47) | `git commit` | `dotnet format` and ESLint/Prettier on staged files, the Vitest tests related to staged SPA files, gitleaks on staged changes, commitlint on the message | — |
| **PR** (required checks, #33 / #44) | Every PR and push to `master` | Release build with zero warnings. Format and lint, typecheck. Unit + property, component/API, authorization matrix, architecture, contract, migration and messaging integration suites. Frontend tests with coverage thresholds (≥ 70 % `src/features`). Domain coverage ≥ 80 %. Visual regression (UI paths). Component-level axe. Playwright `@smoke` incl. axe. Security (#45): CodeQL for C#, TypeScript and Actions (no new alerts at the code scanning threshold), dependency review (no added dependency with a high or critical vulnerability or a GPL/AGPL/SSPL license), gitleaks on the PR's commits, Trivy fs (no HIGH or CRITICAL vulnerability, secret or misconfiguration). Trivy image scan in the image build job, once images exist (#58). | Test and coverage summaries in the CI job summaries, TRX and coverage reports as artifacts ([§4.4](#44-the-pr-gate-today-and-skipped-tests)). Quarantined tests (separate job). Every CodeQL and Trivy finding, of every severity, in the Security tab. |
| **Weekly** | Schedule on `master` | — | Scheduled CodeQL and Trivy fs re-scans of `master` (new queries and new advisories against unchanged code), OpenSSF Scorecard rating (README badge). |
| **Mutation** (#95) | Manual dispatch of `mutation.yml`, and pull requests that change the mutation set-up | Mutation score ≥ 60 % on every `*.Domain` project. | StrykerJS score of `src/features` (trend). |
| **Pre-release** (before a milestone pre-release or `v2.0.0`) | Manual dispatch / release-please PR (#46) | On the release commit, each run by manual dispatch against the Aspire AppHost: the full E2E suite (`e2e-full.yml`) is green and the E2E flake rate over the last two weeks of `e2e-full` runs is under 2 % ([§6](#6-flaky-test-policy)); k6 (`performance.yml`) meets its budgets; the ZAP baseline passes. Resilience/chaos scenarios. A mutation run on the release commit with ≥ 60 % on every `*.Domain` project. No open high/critical security findings. No test quarantined for more than 7 days. Manual accessibility checklist complete (`v2.0.0`). | Release notes list known limitations. E2E flake report: the tests that passed only on the retry, per run and over the window (`tests/e2e/scripts/flake-rate.ts`). k6 budget table. |
| **Deploy** (#59) | Merge to `master` → `dev`, approval → `demo` | Migration jobs (the migrator images) succeed. Health probes are ready. Post-deploy Playwright `@smoke` passes. A failure triggers automatic rollback to the previous revision. `demo` promotion requires a green `dev` smoke run. | Deployment duration (< 20 min target). |
| **Continuous** (#96) | Always | Availability test and SLO burn-rate alerts | Azure Monitor workbook |

A red **blocking** gate means: the PR does not merge, the release is not cut, or the revision is not promoted. Gates are never bypassed by an admin merge. If a gate is wrong, fix the gate in its own PR.

### 4.2 Coverage and mutation targets

| Scope | Metric | Target | Enforced where |
|---|---|---|---|
| `*.Domain` projects | Line coverage | **≥ 80 %** | PR (coverlet + ReportGenerator, Cobertura) |
| SPA `src/features/**` | Line coverage | **≥ 70 %** | PR (Vitest `coverage.thresholds` per glob) |
| SPA `src/**` (all of it, `src/features` included) | Line coverage | ≥ 60 % (floor) | PR (Vitest global `coverage.thresholds`) |
| `*.Domain` projects | Mutation score | **≥ 60 %** per project | On demand + pre-release (Stryker.NET `thresholds.break: 60`, `mutation.yml`) |
| SPA `src/features/**` | Mutation score | Reported trend | On demand + pre-release (StrykerJS, `mutation.yml`) |
| Everything else (`*.Api`, BuildingBlocks, BFF) | Line and branch coverage | Reported, not gated | PR summary |

**Why these numbers and not 100 %:**

- Coverage measures which lines ran, not what was checked. Past roughly 80 % on domain code, extra coverage tends to come from trivial getters, generated code, or tests with weak assertions written to satisfy the metric.
- The domain is where the business rules live and where a defect is most expensive, so it gets the highest bar. API and infrastructure code is covered better by component and integration tests, whose value is not measured well by line coverage.
- The mutation score is the counterweight: it answers "would the tests notice if this rule changed?". 60 % is a realistic starting break threshold for a new codebase. It is reviewed after M4 and raised if the score settles well above it.
- Generated code (EF migrations, OpenAPI clients) and `Program.cs` composition roots are excluded from coverage, and the exclusions are listed in the coverage configuration, not scattered `[ExcludeFromCodeCoverage]` attributes. In the SPA these are `src/main.tsx`, the tests, the test utilities (`src/test`), the features' test-only `testing/` folders, stories and type-only files (`vitest.config.ts`).
- The SPA floor of 60 % on all of `src` catches untested glue code (shared UI, the app shell, API helpers) without asking it to meet the feature bar. Every file under `src` counts, including files no test imports (as 0 %).
- **Empty `src/features`.** Until the first feature (M3), the `src/features/**` threshold matches no file. Vitest then checks nothing for that glob: it neither fails nor says so. The CI coverage summary (`src/Frontend/scripts/coverage-summary.ts`) states it explicitly ("not active yet, no feature files"), and from the first file under `src/features` on the gate applies, whether or not a test imports that file.
- SPA branch coverage is measured on the code the React Compiler produces (tests run the compiled components, as the app does), and the compiler adds a branch for its memoization cache to every component. SPA branch numbers therefore read lower than the source suggests, which is one more reason the gates are on lines.

### 4.3 Performance budgets

The canonical budgets, the environment they hold for (a shared 4-vCPU GitHub-hosted runner running the whole stack,
not production hardware) and the measured numbers are in [Quality attributes](../architecture/05-quality-attributes.md).
k6 enforces them as thresholds ([`tests/performance/budgets.js`](../../tests/performance/budgets.js)), all scenarios at
once against the AppHost:

| Scenario | Budget | Source |
|---|---|---|
| Observation batch ingestion | 200 observations/s sustained, error rate < 1 % | #91 |
| Observation ingestion acknowledgment | p95 < 200 ms | [NFRs](../archive/v0.6/product/non-functional-requirements.md) |
| Dashboard read | p95 < 300 ms | #91 |
| Case list | p95 < 200 ms | #91 |
| Abnormal observation → alert raised | p95 < 30 s, every probe alerts | [NFRs](../archive/v0.6/product/non-functional-requirements.md) |

The BFF's p95 < 500 ms is a service level objective of the operated demo, not a k6 budget
([quality attributes, service level objectives](../architecture/05-quality-attributes.md#service-level-objectives), #96).

### 4.4 The PR gate today and skipped tests

The PR gate is implemented by [`.github/workflows/ci.yml`](../../.github/workflows/ci.yml) (#44). Its jobs are the required checks of the `master` ruleset: `build`, `format`, `migration-bundles`, `unit-tests`, `architecture-tests`, `contract-tests`, `integration-tests`, `apphost-smoke`, `coverage`, `web`, `web-visual`, and `e2e-smoke`. The `web` job (#51, #55) installs, lints, type-checks and format-checks the v2 SPA in `src/Frontend`, runs its Vitest suite with the coverage gates of [§4.2](#42-coverage-and-mutation-targets), runs every Storybook story as an interaction and axe test in both themes (#52) and builds it; `web-coverage-comment` posts its coverage summary on the pull request (not required). The `web-visual` job (#52) builds the static Storybook and runs the visual regression tests (layer 10) on an arm64 runner, the platform of the baselines. The `context-template` job generates a context from the template into a throwaway copy and runs its tests, the architecture tests and the contract tests there (#174). The `coverage` job merges the coverage of all test jobs into the job summary and enforces the domain coverage gate below. [CONTRIBUTING.md](../../CONTRIBUTING.md#continuous-integration) explains how to reproduce each job locally. The security gates run in their own workflows (#45): `codeql (<language>)`, `dependency-review`, `gitleaks` and `trivy-fs` ([CI/CD Pipeline, "Security workflows"](../deployment/ci-cd.md#security-workflows), which also lists the recommended required checks). The `e2e-smoke` job (#56) runs the Playwright `@smoke` tests (layer 12) against the AppHost, which the suite's global setup starts, and uploads the report and the failure artifacts. The full E2E suite runs on demand in [`e2e-full.yml`](../../.github/workflows/e2e-full.yml) (manual dispatch, no schedule). The other PR gates in [§4.1](#41-gates) arrive with their issues (#90 and others).

**Skipped tests.** A skipped test checks nothing, so a skip has to be deliberate and visible. Every test job lists its skipped tests with their reasons in the job summary. Skips are allowed only for these reasons:

- An integration test skips when Docker is not available, which only happens on a laptop. CI sets `CAREBRIDGE_REQUIRE_DOCKER=true`, so a missing Docker endpoint fails the test instead.
- An acceptance case that a v2 rule superseded is skipped with the reason in its catalog, for example `TE-17` ([how to write tests §5](how-to-write-tests.md#5-acceptance-case-catalogs)).
- A theory with no data is skipped (`SkipTestWithoutData`). This is the architecture skip policy below. The four per-event theories in `Contracts.Tests` behave the same way while no context publishes an integration event; they are reported in the `contract-tests` summary but not yet enforced.

**Architecture skip policy.** Seven architecture tests run once per context or per context project: the four per-context rules in `V2ArchitectureTests` and three layout checks in `SolutionLayoutTests`. While `src/Contexts` holds no context project, they have no data and are reported as skipped. That is **allowed until the first context arrives (M3)**. From the first context onward, **a skipped architecture test fails CI**: the `architecture-tests` job runs `scripts/ci/check-architecture-skips.sh`, which fails when `src/Contexts/<Context>/<Project>/<Project>.csproj` exists and the architecture TRX results contain any skipped test. The rule self-tests, which prove that deliberate violations fail, run in the same job and never skip.

**Domain coverage gate.** The ≥ 80 % line-coverage target for `*.Domain` projects ([§4.2](#42-coverage-and-mutation-targets)) is blocking since the first `*.Domain` project, `CareManagement.Domain` (#61): the `coverage` job runs `scripts/ci/domain-coverage-gate.py` on the merged Cobertura report and fails when any `*.Domain` project is below 80 % or missing from the report. Coverage of the other projects is reported only.

### 4.5 Mutation testing

Mutation testing (layer 17, #95) runs in [`.github/workflows/mutation.yml`](../../.github/workflows/mutation.yml): on
manual dispatch, before each release, and on pull requests that change the mutation set-up (the Stryker
configurations, `scripts/ci/run-mutation.sh`, `scripts/ci/mutation-summary.py`, `tests/Directory.Build.targets` and
the workflow). There is no schedule ([ADR-019, amendment #95](../decisions/019-test-strategy-and-quality-gates.md#amendments)).

- **Stryker.NET on `*.Domain`.** One job per context runs `scripts/ci/run-mutation.sh <Context>`, which mutates
  `<Context>.Domain` and runs `<Context>.Domain.Tests` against each mutant with the configuration in
  `tests/<Context>.Domain.Tests/stryker-config.json` (mutation level Standard, thresholds high 80, low 60, **break
  60**). A project below 60 % fails its job. The script also fails when a `*.Domain` project has no configuration, and
  the `carebridge-context` template ships one, so a new context is measured from its first run.
- **The test runner.** Stryker.NET uses its Microsoft Testing Platform runner (`"test-runner": "mtp"`). Under VSTest an
  xUnit v3 test project runs its tests in a child process, out of reach of Stryker's data collector, so no mutant would
  be active and every one would survive. Only the builds that `run-mutation.sh` starts (`CareBridgeMutationTesting=true`)
  switch the `*.Domain.Tests` projects to `xunit.v3.mtp-v2` with the MTP command line (`tests/Directory.Build.targets`,
  with a separate lock file under `obj/`); `dotnet test`, CI and the committed lock files stay as they are.
- **StrykerJS on `src/features`.** One job per feature folder runs `pnpm test:mutation` with `MUTATION_FEATURE` set
  (`src/Frontend/stryker.config.js`): the Vitest runner on the `unit` project only (`vitest.mutation.config.ts`, with
  longer timeouts for instrumented code), per-test coverage, static mutants ignored, no break threshold. All of
  `src/features` is about 7,000 mutants, so the features run in parallel. The tests run in a copy of `src/Frontend`,
  so the ones that read the contracts or a context's README resolve those paths from the repository root
  (`src/test/repo-path.ts`), not from the working directory.
- **Results.** Each job uploads its HTML and JSON report as a `mutation-<project>` artifact (30 days). The `summary` job
  writes the score of every project to the run's summary, fails when a `*.Domain` project is below 60 % or has no
  report, and prints the README badge line: a static shields.io badge with the score of all `*.Domain` projects
  together, updated by hand from a run on `master` ([CONTRIBUTING.md, "Mutation testing"](../../CONTRIBUTING.md#mutation-testing)).
  The workflow needs no secret and no write permission.

The first measurement (#95, 2026-12-05, Stryker.NET 5.2.0, mutation level Standard):

| Project | Mutants tested | Score | Notes |
|---|---:|---:|---|
| `Audit.Domain` | 277 | 78.7 % | |
| `CareManagement.Domain` | 406 | 85.7 % | |
| `Coordination.Domain` | 218 | 83.9 % | |
| `Insights.Domain` | 243 | 77.0 % | 69.1 % before #95 added boundary and asymmetric cases for the dashboard counts, the upcoming-appointment and readmission windows, the overdue boundary, the workload order and the task SLA |
| `Monitoring.Domain` | 569 | 85.4 % | |
| `Notifications.Domain` | 211 | 84.4 % | |
| **All `*.Domain` together** | 1,924 | **83.2 %** | the README badge |

Most surviving mutants are argument guards (`ArgumentNullException.ThrowIfNull`), exception messages and fallbacks of
the out-of-order merge code. The break threshold stays at 60 %; it is reviewed once the scores have settled, as §4.2
says.

StrykerJS 10.1.1 was measured locally on one feature, `notifications` (293 mutants tested): **66.2 %**. Its survivors
sit mostly in the list and inbox components (`NotificationList.tsx` 40 %, `InboxPage.tsx` 53 %); the formatting and
search helpers score 90–100 %. The other features get their first score from the first workflow run.

## 5. Conventions

### 5.1 Naming and structure

- **C# test names:** `Method_State_Expected`, for example `Acknowledge_AlertAlreadyResolved_ReturnsConflict` or `Evaluate_SpO2BelowCriticalThreshold_RaisesCriticalAlert`. The test class is `<Subject>Tests` in a file of the same name. Files named `UnitTest1.cs` are not allowed.
- **TypeScript test names:** `describe` names the unit (component, hook, page) and `it` reads as a behavior sentence, for example `describe('CaseIntakeForm')` → `it('shows a validation error when the discharge date is in the future')`.
- **Playwright:** one spec per journey (`intake-to-plan-activated.spec.ts`). Tags (`@smoke`, `@quarantine`) go in the test title or the `tag` option.
- **Projects:** `<Context>.Domain.Tests`, `<Context>.Api.Tests` and `<Context>.Integration.Tests`, plus `Architecture.Tests`, `Contracts.Tests`, `System.Tests` and `Resilience.Tests`. CI jobs select suites by project name, so do not mix test types in one project.

### 5.2 Writing tests

- **Arrange-Act-Assert.** Separate the three sections with blank lines. Act is a single call. Do not put `if`, loops or `try/catch` in a test. Use a `[Theory]` or `it.each` instead.
- **One assertion concept per test.** Several `Should*` calls are fine when they describe the same outcome, for example the fields of one event; use Shouldly's `ShouldSatisfyAllConditions` for those. Two unrelated outcomes means two tests.
- **Assert on behavior.** Assert on the returned result, the domain events raised, the HTTP response or the visible UI. Avoid verifying calls on mocks. Mocks (NSubstitute) are allowed only at true external boundaries.
- **Snapshots** (Verify) are used for contracts and large structured outputs, not as a shortcut for asserting on simple values. Scrub non-deterministic values (IDs, timestamps). Reviewers read `.received` → `.verified` diffs like code.
- **Locators** in SPA and Playwright tests use roles and accessible names (`getByRole`, `getByLabel`). `data-testid` is a last resort. If an element cannot be found by role, that is often an accessibility bug.

### 5.3 Test data: builders and Object Mothers

- **Builders** (`ACase.Discharged().WithDiagnosis(Diagnoses.HeartFailure).Build()`) create valid aggregates and DTOs with sensible defaults. A test sets only the values it cares about, which keeps the reason for the test visible.
- **Object Mothers** (`Personas.CareCoordinator`, `Patients.HeartFailureStoryPatient`) provide named, reusable scenarios, shared with the demo generator (#99) where useful.
- Builders and mothers live in `BuildingBlocks.Testing` (cross-cutting) or in a `Builders/` folder of the context's test project. In the SPA, factories live next to the MSW handlers.
- All values are synthetic and generated ([§8](#8-synthetic-test-data-policy)).

### 5.4 Time, waiting and asynchrony

- Production code gets time only from `TimeProvider`. Tests use `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`) and advance it explicitly, for example to test SLA due dates, missed milestones or the 48-hour trend window. In the SPA, use `vi.useFakeTimers()` / `vi.setSystemTime()`.
- **No sleeps.** `Thread.Sleep` and `Task.Delay` are banned in test projects through `BannedSymbols.txt` (BannedApiAnalyzers), and Playwright's `waitForTimeout` is banned through ESLint (`playwright/no-wait-for-timeout`). Waits use, instead:
  - Wolverine tracking sessions for messages.
  - Playwright web-first assertions (`await expect(locator).toBeVisible()`).
  - `waitFor` / `findBy*` in React Testing Library.
  - Polling with a timeout helper only for external systems that offer nothing better.
- Wolverine scheduled messages are tested by advancing time or by invoking the scheduled handler directly, not by waiting.

### 5.5 Isolation

- Every test creates the data it needs with new identifiers and asserts only on that data. Tests never depend on seed data, on another test or on execution order.
- PostgreSQL and Service Bus containers are shared per test collection (xUnit v3 collection or assembly fixtures) for speed. Isolation comes from unique data per test, and a fresh database per test class where a test needs empty tables.
- E2E tests seed their own synthetic case through the API at the start of each test, and run in parallel workers with separate persona sessions.
- Tests run in parallel by default. If a test cannot run in parallel, it has a design problem to fix, not a `DisableParallelization` to add.

## 6. Flaky-test policy

A test is **flaky** if it both passes and fails on the same commit without a code change. The cause could be timing, ordering, shared data or the environment. Flaky tests are defects: they teach people to ignore red builds.

1. **Detect.** The full E2E run (`e2e-full.yml`, on manual dispatch, and before each release) reports any test that failed and then passed, and its flake rate, in the job summary. Playwright runs with `retries: 1` in CI only to capture a trace, and a test that passes on retry is reported as `flaky`, not as passed. .NET and Vitest suites do not retry.
2. **Quarantine** (same day). Open an issue with the `flaky-test` label, linking the failing run and its artifacts (every CI test job uploads its TRX results as a `test-results-<suite>` artifact). Mark the test:
   - .NET: `[Trait("Quarantine", "#<issue>")]`
   - Vitest / Playwright: a `@quarantine` tag referencing the issue

   Quarantined tests run in a separate, **non-blocking** CI job so their signal is not lost.
3. **Fix or delete within 1 week.** If the test cannot be made deterministic, delete it and cover the behavior at a lower layer. The pre-release gate fails while any test has been quarantined for more than 7 days.
4. **Limits.** No more than **3** tests may be quarantined at a time. **Authorization-matrix, contract, migration and security tests are never quarantined**: a flake there is fixed immediately or the change that introduced it is reverted.
5. **Track.** The E2E flake rate must stay below 2 % over two weeks (#90). It is measured over the `e2e-full` runs of the window (pull requests' smoke runs do not count): the tests that passed only on the retry, divided by the tests that ran (passed, failed or flaky; skipped tests did not run), summed over the runs. Each run's job summary prints its own rate; `node tests/e2e/scripts/flake-rate.ts` (in `tests/e2e`: `pnpm flake-rate`, default `--days 14`) downloads the runs' `e2e-full` artifacts with the GitHub CLI, kept for 14 days, and prints the rate per run and over the window. It is checked before each release ([§4.1](#41-gates), Pre-release); a rate above the target is triaged like any flake, test by test.

## 7. Test-failure triage

When a gate turns red:

1. **On a PR:** the author fixes it before merging. Do not re-run a failed job hoping it turns green without first reading the failure. If a re-run passes, the test is flaky: follow [§6](#6-flaky-test-policy).
2. **On `master`, a full run or a deploy:** `master` must stay releasable.
   - If the cause is not clear within **30 minutes**, revert the offending commit and investigate on a branch.
   - A failed deploy smoke test has already rolled back automatically (#59). Open a `bug` issue with the run link.
3. **Classify** the failure on the issue:
   - **product defect:** fix it and add a regression test at the lowest layer that catches it.
   - **test defect:** fix the test.
   - **environment / infrastructure:** fix the pipeline, emulator or container setup.
   - **flaky:** follow [§6](#6-flaky-test-policy).
4. **Evidence** used for diagnosis:
   - TRX results and coverage.
   - Playwright traces, videos and screenshots (uploaded on failure).
   - Verify `.received` files.
   - k6 summaries.
   - OpenTelemetry traces from the Aspire dashboard or Azure Monitor, correlated by `traceId` from ProblemDetails.

## 8. Synthetic test data policy

Per [ADR-010](../decisions/010-synthetic-data-only.md), CareBridge never processes real Protected Health Information, and that applies to tests as well:

- **No real PHI, ever.** No real names, dates of birth, addresses, phone numbers, MRNs, insurance identifiers or clinical narratives, not even "anonymized" ones. Anything copied from a real record is real data.
- **Generated identifiers.**
  - IDs are generated GUIDs or UUIDv7 values.
  - Human-readable identifiers use an obviously synthetic format, for example MRN `SYN-000123`.
  - Names come from Bogus with a fixed seed, or are clearly fictional.
  - Email addresses use reserved domains (`example.com`, `example.org`).
  - Phone numbers use fictional ranges.
- **Deterministic.** Random generators (Bogus, CsCheck) are seeded. A failing CsCheck seed is recorded so the case can be replayed.
- **Clinical values** (vitals, LOINC codes, diagnoses) may be realistic, because realism without identity is the point of synthetic data. Reference ranges come from the documented catalog (#111).
- **Artifacts are data too.** Snapshots, screenshots, Playwright traces, videos and k6 outputs contain only synthetic data, so they can be uploaded as CI artifacts and used in docs.
- **No real credentials in fixtures.** Persona passwords for Keycloak, client secrets and connection strings come from environment variables, user secrets or `.env` (gitignored), following the repository's credential rules. Test-only signing keys are generated at test start-up, not committed. gitleaks runs pre-commit and on every PR.
- **Fixtures are reviewed** like production code. The PR checklist asks reviewers to confirm that new fixtures, snapshots and screenshots contain synthetic data only.

## 9. Legacy test migration

v0.6 had 140 unit tests in seven `tests/unit/*` projects on xUnit 2, some using the EF Core in-memory provider. Under the strangler-fig plan ([ADR-013](../decisions/013-strangler-fig-rewrite.md)):

- **Legacy suites kept running** in CI until their code was deleted, so the legacy app stayed verifiably working. They were **not** retrofitted to the new conventions; effort goes into v2 tests instead.
- **Valuable rules are ported as behavior, not code.** The cases are extracted into **acceptance-case catalogs**: data files (input → expected outcome, with the legacy test name for traceability) that drive xUnit v3 theories against the new v2 domain. The catalogs are created in #43 and live in [`tests/AcceptanceCases`](../../tests/AcceptanceCases/README.md). The threshold and audit-mapper cases also ran against the legacy code (`tests/AcceptanceCases.Tests`) until their cutovers (#76, #89), which proved the data matched the legacy behavior.

| Legacy source | Cases | Catalog target | Applied in |
|---|---|---|---|
| `CareBridge.CareGapEngine.UnitTests/ThresholdEvaluatorTests.cs` (deleted at #76) | **19** threshold cases (blood pressure, heart rate, SpO₂, glucose, temperature, weight, alert payload) | Monitoring rules catalog, in `tests/Monitoring.Domain.Tests` | #70: all 19 must pass. The legacy "weight always returns null, change rule deferred" case is replaced by the new trend rule and is kept in the catalog as superseded, with the reason. Since #76 the catalog's only runner is `ThresholdAcceptanceCasesTests`; its legacy run was deleted with the engine. |
| `CareBridge.AuditService.UnitTests` (19 `AuditEventMapper`, 18 `InMemoryAuditStore` and 7 `AuditEventHandler` cases; deleted at #89) | **44** audit cases | Audit mapping and audit-log behavior catalog, in `tests/Audit.Domain.Tests` | #84. Mapping cases are re-keyed to the v2 event types from #40. In-memory store cases become behaviors of the append-only store: ordering, filtering, immutability. The mapper cases run in `Audit.Domain.Tests`, the store and handler cases in `Audit.Integration.Tests`; since #89 they are the catalogs' only runners. |
| `CareBridge.TaskService.UnitTests` (6 `AlertToTaskMapping` and 12 `TaskStateTransition` cases; deleted at #83) | **18** task cases | The `task/alert-to-task-mapping` and `task/task-state-transitions` catalogs, in `tests/Coordination.Domain.Tests` | #77: all 18 run in `TaskAcceptanceCasesTests`. The v2 lifecycle adds `Canceled` (and `cancel`) and keeps every legacy transition and refusal; the alert mapping keeps the severity-to-priority map, the case and the milestone. `AcceptanceCases.Tests` checked each catalog against its legacy test file until #83 deleted it; since then the catalogs' only runner is `TaskAcceptanceCasesTests`. |
| `CareBridge.AppointmentService.UnitTests` (11 `AppointmentStateTransition` cases; deleted at #83) | **11** appointment cases | The `appointment/appointment-state-transitions` catalog, in `tests/Coordination.Domain.Tests` | #78: all 11 run in `AppointmentAcceptanceCasesTests`. The v2 lifecycle keeps the v0.6 state machine; the missed-appointment check, which never changes the status, is specified by the domain's own tests. `AcceptanceCases.Tests` checked the catalog against its legacy test file until #83 deleted it; since then the catalog's only runner is `AppointmentAcceptanceCasesTests`. |

- Other legacy tests (case state transitions, dashboard and timeline handlers) were re-specified as v2 tests when the owning context was rewritten (#61, #86). They were not ported one-to-one.
- **Legacy test projects were deleted at each cutover**, together with the code they tested:

| Cutover | Legacy test projects deleted |
|---|---|
| #68 (care-management) | `CareBridge.CaseService.UnitTests` (deleted; covered by the CareManagement tests, see [`tests/AcceptanceCases`](../../tests/AcceptanceCases/README.md#cut-over-legacy-tests)) |
| #76 (monitoring) | `CareBridge.CareGapEngine.UnitTests` (deleted; its 19 cases run from the threshold catalog in `Monitoring.Domain.Tests`, see [`tests/AcceptanceCases`](../../tests/AcceptanceCases/README.md#cut-over-legacy-tests)). The Observation Service had no tests. |
| #83 (coordination and notifications) | `CareBridge.TaskService.UnitTests`, `CareBridge.AppointmentService.UnitTests` (deleted; their 29 cases run from the task and appointment catalogs in `Coordination.Domain.Tests`, see [`tests/AcceptanceCases`](../../tests/AcceptanceCases/README.md#cut-over-legacy-tests)). The Notification Service had no tests. |
| #89 (audit and insights, shared libraries) | `CareBridge.AuditService.UnitTests`, `CareBridge.ReportingService.UnitTests`, `CareBridge.Contracts.UnitTests` (deleted; the 44 audit cases run from the audit catalogs in `Audit.Domain.Tests` and `Audit.Integration.Tests`, the reporting rules are covered by the Insights tests, see [`tests/AcceptanceCases`](../../tests/AcceptanceCases/README.md#cut-over-legacy-tests)) |

Since #89, `tests/unit/` no longer exists and every test in the repository follows this strategy.

## 10. Definition of Done: test checklist

PR templates and CONTRIBUTING.md reference this list. Tick what applies, and say why for any item that does not apply.

- [ ] The test types listed under **"Test requirements"** in the issue are implemented and run in CI.
- [ ] New or changed behavior is tested at the **lowest layer** that can prove it (domain → component → integration → E2E).
- [ ] Domain changes keep `*.Domain` coverage **≥ 80 %**, and SPA feature changes keep `src/features` **≥ 70 %**.
- [ ] New endpoints have component tests (happy and error paths, ProblemDetails) and an **authorization-matrix** entry.
- [ ] API or event changes update the **OpenAPI / JSON Schema snapshots**. Breaking changes carry a version bump.
- [ ] Schema changes include an EF Core migration, and the **migration test** passes.
- [ ] UI changes include component tests, updated stories and visual baselines, and pass **axe** with no violations.
- [ ] User-journey changes update the affected **Playwright** journey or `@smoke` test.
- [ ] Tests follow the conventions: `Method_State_Expected` / behavior names, Arrange-Act-Assert, one concept per test, builders, `TimeProvider`, no sleeps, isolated data.
- [ ] No flaky test is added. Any quarantined test has a `flaky-test` issue.
- [ ] Fixtures, snapshots, screenshots and traces contain **synthetic data only** and no credentials.
- [ ] CI is green with zero warnings, and security scans show no new high/critical findings.

## 11. Tooling reference

| Area | Tools |
|---|---|
| .NET test framework | xUnit v3 (in VSTest mode through `xunit.v3.mtp-off`, chosen to run next to the legacy suites; they are deleted since #89, so the move to Microsoft Testing Platform is unblocked), Shouldly, NSubstitute (external boundaries only), CsCheck, Verify, `Microsoft.Extensions.TimeProvider.Testing` |
| .NET infrastructure | `Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory`), Testcontainers for .NET (PostgreSQL), Azure Service Bus emulator, Aspire.Hosting.Testing, Wolverine tracking sessions |
| .NET test harness | `CareBridge.BuildingBlocks.Testing`: PostgreSQL and Service Bus emulator fixtures, `AspireAppFixture<TAppHost>`, `TestClock`, builders and Object Mothers (Bogus, fixed seeds), personas and test tokens, `Eventually`, acceptance-case catalog loader |
| .NET quality | ArchUnitNET (`TngTech.ArchUnitNET.xUnitV3`), coverlet collector + ReportGenerator (local tool, `scripts/test-coverage.sh`), Stryker.NET, BannedApiAnalyzers |
| Frontend | Vitest 5 (jsdom, `@vitest/coverage-v8`), React Testing Library, `@testing-library/user-event`, `@testing-library/jest-dom`, MSW, axe-core, Storybook, StrykerJS |
| End-to-end | Playwright (`@playwright/test`), `@axe-core/playwright`, `eslint-plugin-playwright` |
| Non-functional | k6, Polly chaos strategies (Polly v8 `Polly.Simmy`), Azure Monitor standard availability tests |
| Security | CodeQL, GitHub dependency review, gitleaks, Trivy, OWASP ZAP baseline, Dependabot, OpenSSF Scorecard |

Package versions are pinned through central package management (#35) and pnpm's lockfile, and are updated by Dependabot. This document names tools, not versions, except where the major version is a decision (xUnit v3, Vitest 5). One exception: `Verify.XunitV3` is held at 32.0.1, the last MIT-licensed release, because later versions change the license terms; Dependabot must not raise it without the owner's decision.

How to use the harness, run the categories and measure coverage: [How to write tests](how-to-write-tests.md).
