# Roadmap

CareBridge is being rewritten incrementally from v0.6 (.NET 9, archived at [`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy)) to **v2** on .NET 11, Aspire, React 19 and Azure Container Apps. The strategy is a strangler-fig rewrite on trunk; see [ADR-013](docs/decisions/013-strangler-fig-rewrite.md).

The backlog lives in GitHub Issues: the pinned [v2 Rewrite Program (#10)](https://github.com/artemsemdev/CareBridge/issues/10), one epic per milestone, and every work item with acceptance criteria. The full assessment and plan is in [docs/v2/rewrite-plan.md](docs/v2/rewrite-plan.md). Target dates are on the [milestones page](https://github.com/artemsemdev/CareBridge/milestones). They are forecasts and are re-baselined after M1 from actual throughput. Day-to-day status is on the [CareBridge v2 project board](https://github.com/users/artemsemdev/projects/2).

## Now

- **[M4 · Monitoring & Care Gaps](https://github.com/artemsemdev/CareBridge/milestone/5)**: rewrites observation ingestion and the Care Gap Engine as one `monitoring` context (validated ingestion, configurable rules including the trend rule, event-driven milestone detection, the alert lifecycle). The cutover ([#76](https://github.com/artemsemdev/CareBridge/issues/76)) routes observations and alerts to the monitoring context and deletes the legacy Observation Service and Care Gap Engine, their tests, databases and the legacy alerts page.

## Next

- **Further bounded-context rewrites**, each ending with deletion of the legacy services it replaces:
  - [M5 · Coordination & Notifications](https://github.com/artemsemdev/CareBridge/milestone/6)
  - [M6 · Audit & Insights](https://github.com/artemsemdev/CareBridge/milestone/7)

## Later

- **[M7 · Production Hardening](https://github.com/artemsemdev/CareBridge/milestone/8)**: full E2E, performance, resilience, security (threat model and DAST), accessibility, mutation testing, SLOs, cost guardrails.
- **[M8 · Portfolio Launch](https://github.com/artemsemdev/CareBridge/milestone/9)**: a demo that runs locally with persona logins, final Archify diagrams and story video, rewritten docs, case study, **v2.0.0**.
- **[M9 · Stretch](https://github.com/artemsemdev/CareBridge/milestone/10)**: FHIR R4 intake and export, Kubernetes deployment validated on kind.

## Done

- **[M3 · Care Management](https://github.com/artemsemdev/CareBridge/milestone/4?closed=1)** ([epic #14](https://github.com/artemsemdev/CareBridge/issues/14), released as [`v2.0.0-alpha.3`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.3)): the first bounded-context rewrite. The care-management context has `Case` and `CarePlan` aggregates with explicit state machines and an 80 % domain coverage gate in CI, and care plan templates stored as versioned data and selected by diagnosis. Its API covers intake, sorted cursor-paged lists, case transitions, and care plan and milestone commands, with ETag concurrency and idempotent intake. It publishes integration events through the outbox and runs a missed-milestone scheduler. The v2 SPA has a case list, intake, a case detail page with the care plan and its milestones, and case status actions. At the cutover the BFF was routed to the context and the legacy Case and Care Plan services, their tests, databases and pages were deleted. CI has 21 required checks.
- **[M2 · Walking Skeleton](https://github.com/artemsemdev/CareBridge/milestone/3?closed=1)** ([epic #13](https://github.com/artemsemdev/CareBridge/issues/13), released as [`v2.0.0-alpha.2`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.2)): Keycloak realm as code with demo personas, the YARP BFF with an OIDC cookie session, CSRF, security headers and rate limits, zero-trust service authentication with an authorization matrix, the v2 SPA foundation (Vite 8, React 19, TypeScript 7, Tailwind 4, TanStack Router and Query, shadcn/ui, Storybook), frontend and Playwright E2E test harnesses, chiseled non-root images with SBOM and provenance attestations, and the Azure templates, passwordless identity and CD workflow, provided as a reference and verified locally (the project is not deployed to Azure). CI has 20 required checks.
- **[M1 · Platform Foundation](https://github.com/artemsemdev/CareBridge/milestone/2?closed=1)** ([epic #12](https://github.com/artemsemdev/CareBridge/issues/12), released as [`v2.0.0-alpha.1`](https://github.com/artemsemdev/CareBridge/releases/tag/v2.0.0-alpha.1)): .NET 11 toolchain with central package management and NuGet lock files, Aspire 17 AppHost orchestrating the v0.6 services, building blocks for contracts, API, data (PostgreSQL), messaging (Wolverine outbox/inbox over Service Bus) and observability (OpenTelemetry), the test foundation, a wired context template, CI with 15 required checks, security workflows (CodeQL, dependency review, gitleaks, Trivy, Scorecard), the dev container and release automation.
- **[M0 · Discovery & Decisions](https://github.com/artemsemdev/CareBridge/milestone/1?closed=1)** ([epic #11](https://github.com/artemsemdev/CareBridge/issues/11), closed 2026-12-02): `v0.6-legacy` baseline, credential cleanup, positioning, [ADR-013 to ADR-019](docs/decisions/README.md), [test strategy](docs/testing/test-strategy.md), engineering workflow, ruleset and security settings, [Archify baseline diagrams](docs/diagrams/README.md), and the [messaging spike](spikes/messaging/README.md).

## Not planned

Real patient data or PHI (see [ADR-010](docs/decisions/010-synthetic-data-only.md)), multi-tenancy, certification as a medical device or EHR.
