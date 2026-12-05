# ADR-019: Test Strategy and Quality Gates

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Supersedes:** [ADR-011](011-playwright-e2e-testing.md)
**Related:** [Test strategy](../testing/test-strategy.md), [Rewrite plan §3.3–3.4](../v2/rewrite-plan.md), [ADR-010](010-synthetic-data-only.md), [ADR-013](013-strangler-fig-rewrite.md), [#31](https://github.com/artemsemdev/CareBridge/issues/31)

## Context

v0.6 has 140 unit tests in seven xUnit 2 projects under `tests/unit/` and nothing else (finding F14 in the [rewrite plan](../v2/rewrite-plan.md)):

- There are no integration, contract, end-to-end, frontend, accessibility, performance or security tests. `tests/integration` and `tests/contract` are empty folders.
- ADR-011 chose Playwright for end-to-end testing, but no Playwright test was ever written.
- There is no CI (F15), so even the existing tests are not enforced on any change.
- Two test projects use the EF Core in-memory provider. Those tests pass against a "database" that has no transactions, constraints or SQL, so they say little about the real persistence behavior.
- Test files are named `UnitTest1.cs`, and the useful legacy rules (the 19 `ThresholdEvaluator` cases and the 44 Audit service cases) exist only as code tied to v0.6 types.

The v2 rewrite changes the claims the system makes: a transactional outbox, idempotent consumers, dead-lettering, zero-trust authorization, PHI-minimized event contracts, a tamper-evident audit log and WCAG 2.2 AA. Each of these claims needs a test that would fail if the claim stopped being true. Without that, v2 would repeat v0.6's main credibility problem: documentation that describes guarantees the code does not enforce.

Constraints: one part-time maintainer, a public portfolio repository, synthetic data only (ADR-010), GitHub Actions as the only CI system, and a PR workflow that has to finish in under 12 minutes (#44).

## Decision

Adopt a **complete, enforced test pyramid** with explicit quality gates per pipeline stage. The [test strategy](../testing/test-strategy.md) is the operational document. This ADR records the decisions it rests on.

1. **Pyramid and tools.**
   - Backend: **xUnit v3** with **Shouldly** for unit tests, **CsCheck** for property-based tests, and `WebApplicationFactory` with **Testcontainers** PostgreSQL for component and API tests.
   - Messaging and cross-service tests use **Wolverine tracking sessions** and **Aspire.Hosting.Testing** with the Service Bus emulator.
   - Contract snapshots use **Verify**, and architecture rules use **ArchUnitNET**.
   - Frontend: **Vitest 5** with **React Testing Library** and **MSW**. **Storybook** with Playwright screenshots covers visual regression, and **axe-core** covers accessibility.
   - End-to-end and post-deploy smoke tests use **Playwright** against the Aspire AppHost and the deployed environments.
   - Non-functional suites: **k6** for load, **Polly chaos strategies** for resilience, **Stryker.NET** and **StrykerJS** for mutation, and an **Azure Monitor standard availability test** for synthetic monitoring.
   - Security scanning: **CodeQL**, **dependency review**, **gitleaks**, **Trivy** and an **OWASP ZAP** baseline scan.
2. **Quality gates per stage.**
   - **Pre-commit:** lefthook runs format, lint and gitleaks.
   - **Pull request:** required checks cover the build with warnings as errors, every fast and Docker-backed backend suite, frontend tests with coverage thresholds, Playwright `@smoke`, and the security scanners.
   - **Nightly:** the full E2E suite, k6, ZAP and image scans.
   - **On demand and before each release:** mutation testing (amended by #95, see [Amendments](#amendments)).
   - **Pre-release:** chaos scenarios plus everything above against `dev`.
   - **Deploy:** post-deploy smoke tests with automatic rollback.
   - **Continuous:** availability tests and SLO alerts.

   A red gate blocks the merge, the release or the promotion.
3. **Coverage and mutation targets.**
   - Line coverage must be **≥ 80 % on `*.Domain`** projects and **≥ 70 % on the SPA's `src/features`**, enforced in CI. Coverage of other code is reported but not gated.
   - The mutation score must be **≥ 60 % on `*.Domain`** (Stryker.NET break threshold, checked on every mutation run and before each release). StrykerJS results on `src/features` are reported as a trend.
   - There is no 100 % mandate.
4. **No in-memory database providers in integration tests.** Persistence and messaging tests run against real PostgreSQL (Testcontainers) and the Service Bus emulator. The EF Core in-memory provider and SQLite-as-PostgreSQL-substitute are banned in v2 test projects. Domain unit tests do not touch persistence at all.
5. **Determinism.**
   - Time comes from `TimeProvider`, using `FakeTimeProvider` in tests.
   - `Thread.Sleep`, `Task.Delay` and `waitForTimeout` are banned in tests and enforced by analyzers and lint rules.
   - Asynchronous effects are awaited through Wolverine tracking or Playwright web-first assertions.
   - Each test owns its data.
6. **Flaky-test policy.**
   - A flaky test is quarantined with the `flaky-test` label and a tracking issue, and runs in a non-blocking job.
   - It is fixed or deleted within **one week**.
   - Authorization-matrix, contract and security tests are never quarantined. A flake in those suites is treated as a defect.
7. **Synthetic test data only (ADR-010).**
   - Fixtures are built with builders and Object Mothers that use generated identifiers and deterministic seeds.
   - No real PHI and no real credentials appear in any fixture, snapshot, trace or screenshot.
   - Fixtures are reviewed like production code.
8. **Legacy tests are ported as behavior, not code.** The 19 `ThresholdEvaluator` cases and the 44 Audit service cases become data-driven acceptance-case catalogs (#43, applied in #70 and #84). Each legacy test project is deleted in the cutover issue of its bounded context (#68, #76, #83, #89).
9. **ADR-011 is superseded.** Playwright remains the end-to-end tool and the `tests/e2e` location stays. What changes:
   - E2E tests run against the Aspire AppHost instead of docker-compose.
   - Component tests use Vitest + React Testing Library instead of Playwright's experimental component testing.
   - Accessibility and post-deploy smoke tests are added.

Every implementation issue lists its required suites under "Test requirements", and the Definition of Done references this strategy.

## Consequences

**Positive:**

- Every architectural claim (outbox atomicity, inbox de-duplication, dead-lettering, RBAC, PHI-free events, append-only audit, budgets, WCAG) has a named test suite that fails when the claim breaks.
- Real PostgreSQL and a real broker in tests catch the defects in-memory fakes hide: constraint violations, transaction scope, concurrency tokens, migrations and serialization.
- Contract snapshots make API and event changes visible in review and block unversioned breaking changes.
- Fixed gates per stage give reviewers and future contributors a predictable bar, and the PR template can link to a single checklist.
- Mutation testing shows whether the domain tests actually check behavior, rather than relying on coverage numbers alone.

**Negative:**

- Docker is required for most backend suites, locally and in CI. Container start-up adds time, which is mitigated by reusing fixtures per test collection and parallel CI jobs.
- The toolset is broad: two test runtimes (.NET and Node) and about twenty tools, all of which Dependabot has to keep current.
- Snapshot tests need discipline: accepting a changed snapshot is a reviewable decision, not a reflex.
- Nightly and pre-release suites can fail after a merge. Someone has to own triage, which is the solo maintainer, with the triage rules in the strategy document.
- The coverage and mutation thresholds are judgment calls and may need tuning after M3, when real domain code exists.

## Alternatives Considered

**100 % coverage mandate:** Rejected. Beyond roughly 80 % on domain code, extra coverage mostly comes from tests of trivial code or tests that execute lines without asserting behavior. The mutation score is a better measure of test quality, so the gate is "useful coverage + mutation score", not a vanity number.

**Pact consumer-driven contracts instead of schema snapshots:** Pact fits independent teams that deploy independently and need a broker to negotiate contracts. CareBridge is a single repository with one maintainer, so the producer and every consumer change in the same PR. Verify snapshots of the OpenAPI documents and the exported event JSON Schemas, plus a compatibility check, give the same protection against breaking changes without running a Pact Broker. Pact can be revisited if contexts ever move to separate repositories.

**Cypress instead of Playwright:** Rejected for the reasons in ADR-011, which still hold: Playwright supports multiple browsers natively, has built-in parallelism and a trace viewer, and handles multi-origin OIDC redirects, which matter now that the BFF performs a real OIDC login (ADR-018).

**Jest instead of Vitest:** Vitest uses the same Vite configuration and transform pipeline as the SPA, runs ESM and TypeScript natively, and offers a browser mode and V8 coverage. Jest would need a separate Babel or ts-jest transform setup that duplicates the build. Rejected.

**NUnit or MSTest instead of xUnit v3:** All three are viable. xUnit v3 was chosen because the legacy suite already uses xUnit, it supports the Microsoft Testing Platform, it has assembly fixtures and first-class cancellation, and its ecosystem (Verify, ArchUnitNET, Testcontainers) is well established. Switching frameworks would add churn without a capability gain.

**EF Core in-memory provider or SQLite instead of Testcontainers:** Banned for integration tests, for these reasons:

- The in-memory provider is not a relational database. It ignores transactions, foreign keys, unique constraints and the `xmin` concurrency token, and it evaluates LINQ in memory, so queries that fail to translate to SQL still pass.
- SQLite differs from PostgreSQL in types, collation, JSON support and SQL dialect.
- Microsoft's EF Core testing guidance itself discourages the in-memory provider for testing.
- Most importantly, the outbox guarantee depends on the business write and the outbox write sharing one real transaction, which only a real PostgreSQL can show.

Testcontainers costs a few seconds per fixture, which is an acceptable price for tests whose results can be trusted.

**Keep ADR-011 and add a separate ADR per test type:** Rejected. The test types depend on each other: gates, data policy and ownership of pipeline stages have to be decided together. One ADR plus one operational document is easier to keep consistent than many small ones.

## Amendments

**#95, 2026-12-05: mutation testing runs on demand and before each release, not weekly.** §2 put mutation testing in a
weekly scheduled stage. CareBridge runs no scheduled CI for its test suites (a portfolio demo with one maintainer, and
the full E2E suite already moved to manual dispatch), so the mutation workflow (`.github/workflows/mutation.yml`) runs
on manual dispatch, before each release, and on pull requests that change the mutation set-up itself (the Stryker
configurations, the scripts and the workflow). The targets of §3 are unchanged: each `*.Domain` project fails its run
below a 60 % mutation score, and the StrykerJS score of `src/features` is reported, not gated. Stryker.NET runs the
domain tests through its Microsoft Testing Platform runner: under VSTest an xUnit v3 project runs its tests in a child
process that Stryker cannot reach, so only the mutation builds switch the `*.Domain.Tests` projects to the MTP build of
xUnit v3 (`tests/Directory.Build.targets`); `dotnet test` and CI keep VSTest mode. See the
[test strategy §4.5](../testing/test-strategy.md#45-mutation-testing).
