# CareBridge v2 — Rewrite Assessment, Plan, and Scope of Work

| | |
|---|---|
| **Status** | Proposed — ratified through ADR-013…ADR-018 (Milestone M0) |
| **Date** | 2026-12-02 |
| **Baseline** | `v0.6 Hardened` (commit `d4c3d62`), to be tagged `v0.6-legacy` |
| **Target** | `v2.0.0` — publicly demoable portfolio release on Azure |
| **Tracking** | GitHub Issues → pinned issue **"CareBridge v2 Rewrite Program"**, one epic per milestone (M0–M9) |

---

## 1. Executive Summary

CareBridge v0.6 has a credible product idea and a solid domain model. The engineering foundation underneath it has three problems:

1. **It is out of support.** Every project targets `net9.0`, and .NET 9 reached end of support on **2026-11-10** together with .NET 8.
2. **Its reliability and security claims are not enforced in code.** There is no authentication, the audit trail is in memory, events are lost when the broker is down, and failing messages are requeued forever.
3. **The documentation describes a system that does not exist yet.** It covers Azure FHIR, Cosmos DB, Service Bus, AKS, Key Vault, Workload Identity, Helm, Terraform and CI/CD, none of which is implemented. For a portfolio project shown to customers, this gap between docs and reality is the biggest credibility risk.

**Recommendation:** do an **incremental strangler-fig rewrite** on trunk. It has four parts:

- Move to **.NET 11 / C# 15 + Aspire 17**, using a modern building-block platform.
- **Right-size 9 services + gateway into 6 bounded-context services + a YARP BFF.** This removes the synchronous coupling between services.
- Rebuild the SPA on **React 19.3 / TypeScript 7 / Tailwind v4 / TanStack**.
- Deploy a **walking skeleton to Azure Container Apps early**, then replace one bounded context at a time until the legacy code can be deleted.

The finished product is a live demo with persona logins and synthetic data. It ships with a documented architecture, every diagram produced with **Archify**, and a before/after case study.

**Size:** 10 milestones, 10 epics, 96 implementation issues, ≈ 144 ideal engineering days (AI-assisted sizing). Target calendar at ~4 focused days/week: **2026-12-07 → 2027-08-20** for v2.0.0. Stretch scope (FHIR R4, Kubernetes) follows by 2027-09-10. The forecast is re-baselined from actual throughput at the end of M1. At v0.6's observed velocity it could compress substantially.

---

## 2. Current-State Assessment (v0.6)

### 2.1 Inventory

| Area | What exists |
|---|---|
| Backend | 9 ASP.NET Core Minimal API services + 1 gateway, .NET 9, EF Core 9 / SQL Server, RabbitMQ via a hand-rolled client |
| Shared | `Shared.Contracts` (14 events, 13 enums), `Shared.Infrastructure` (eventing, middleware, health, resilience, Serilog, OTel) |
| Frontend | React 19.2, Vite 8, Tailwind 3, React Router 7, React Query 5 — 6 pages |
| Tests | 140 unit tests in 7 projects; **0** integration, contract, E2E or frontend tests |
| Infra/CI | `docker-compose.yml` (SQL Server, RabbitMQ, Azurite); **no** CI workflows, Dockerfiles, Helm or Terraform (`deploy/helm`, `infra/terraform`, `tests/integration`, `tests/contract` are empty) |
| Docs | ~6,000+ lines across PRD, architecture, 12 ADRs, runbooks and delivery plans |

### 2.2 Strengths worth keeping

- **Product framing:** a narrow, believable domain (the first 30 days after discharge) with a PRD, personas, workflows and NFRs.
- **Domain events vocabulary** and the event catalog, database-per-service ownership, cursor pagination, RFC 7807 ProblemDetails, the split between startup, readiness and liveness health checks, and resilience handlers.
- **Domain rules with tests:** the `ThresholdEvaluator` (19 tests) and the Audit service (44 tests: 19 `AuditEventMapper`, 18 store, 7 handler). Their test cases should be ported as acceptance cases.
- **ADR discipline**, the runbook concept, and the **synthetic-data-only** stance (ADR-010).

### 2.3 Findings

Severity: 🔴 High · 🟠 Medium · 🟡 Low. Each finding is linked to the issue that resolves it.

| # | Sev | Finding | Evidence |
|---|---|---|---|
| F1 | 🔴 | **.NET 9 is out of support** since 2026-11-10; all 20 projects target `net9.0`. | `*.csproj` |
| F2 | 🔴 | **No authentication or authorization.** The gateway injects a mock `CareCoordinator` principal, and the flag defaults to `true` when config is missing. No service calls `AddAuthentication`, so backend APIs answer anonymous calls. | `src/gateway/CareBridge.Gateway/Program.cs` |
| F3 | 🔴 | **Poison-message hot loop.** The consumer reads the `x-retry-count` header, but nothing ever writes it. A failing message is nack'ed and requeued forever. There is no dead-letter queue. | `Shared.Infrastructure/Eventing/EventConsumerBackgroundService.cs` |
| F4 | 🔴 | **Dual-write / lost events.** Services commit to the DB, then publish best-effort and swallow failures. There is no transactional outbox, and consumers have no inbox. | Every `Program.cs` that publishes |
| F5 | 🔴 | **The "immutable" audit trail lives in memory**, as do the reporting read models. A restart wipes the audit log and the dashboard. | `InMemoryAuditStore.cs`, `InMemoryReadModelStore.cs` |
| F6 | 🔴 | **A credential is committed.** The tracked `.env.example` contains a concrete SA password and full connection strings. This violates the repo's own CLAUDE.md rule. | `.env.example` |
| F7 | 🟠 | The publisher does sync-over-async in its constructor, shares one `IChannel` across concurrent requests, has no publisher confirms and does not reconnect. | `RabbitMqEventPublisher.cs` |
| F8 | 🟠 | W3C trace context is not propagated through messages (only a correlation id), so distributed traces break at every async hop. | Eventing code |
| F9 | 🟠 | **Temporal coupling inside "async" flows.** Care Plan calls Care-Gap over HTTP inside an event handler, and Care-Gap polls Care Plan over HTTP to scan milestones. These are distributed-monolith traits. | `TaskCompletedHandler.cs`, `MilestoneScanBackgroundService.cs` |
| F10 | 🟠 | **PHI is broadcast on the bus.** `CaseCreated` carries the patient name and diagnosis to every subscriber, and Reporting stores names. This contradicts the minimum-necessary claims in the docs. | `CaseEvents.cs`, `DashboardSummary.cs` |
| F11 | 🟠 | Case status `PATCH` accepts any transition with no 409, which breaks the repo's own convention. | `CaseService/Program.cs` |
| F12 | 🟠 | All service logic sits in `Program.cs` files of 200–300 lines. Entities are anemic, validation is if-chains, and there is no OpenAPI. | All services |
| F13 | 🟠 | The hand-rolled gateway proxy forces `application/json` on every response, drops upstream headers (`Location`, `ETag`), and duplicates query-string building. CORS is hard-coded. | Gateway |
| F14 | 🟠 | There are no integration, contract, E2E or frontend tests. ADR-011 (Playwright) was accepted but never implemented. Test files are named `UnitTest1.cs`. | `tests/` |
| F15 | 🟠 | **There is no CI/CD at all**, despite `docs/deployment/ci-cd.md`. No container images or IaC exist despite the deployment docs. | `.github/` |
| F16 | 🟠 | **Docs–reality gap.** The architecture docs (Azure, Kubernetes, Cosmos DB, FHIR) and the GitHub description ("on Azure AKS … FHIR-based workflows") describe capabilities that do not exist. | `docs/architecture/*`, repo description |
| F17 | 🟡 | Compliance comments (`// PHI:`, `// Audit:`, `// HIPAA …`) are repeated on nearly every endpoint, plus a 338-line comment catalog. This is noise, not enforced controls. | All services, `docs/developer/comment-reference-catalog.md` |
| F18 | 🟡 | Frontend problems: Vite template leftovers (README, `hero.png`, `react.svg`, `vite.svg`, `App.css`), a 680-line `CaseDetailPage`, hand-copied DTO types, a fetch wrapper that discards ProblemDetails, Tailwind 3, and no tests. | `src/web/carebridge-ui` |
| F19 | 🟡 | There is no central package management or shared build props. Package versions are duplicated across 20 csproj files, and EF Core telemetry uses a beta package. | `*.csproj` |
| F20 | 🟡 | Local orchestration is manual: Compose for infrastructure, then 10 `dotnet run` terminals with a sourced `.env`. | `docs/developer/local-development.md` |
| F21 | 🟠 | **`master` has no protection**: no ruleset, no branch protection, no required checks. Dependabot security updates are disabled. | Repo settings |
| F22 | 🟡 | **Weak repository identity.** No topics or homepage, and the description overclaims AKS/FHIR. There is no ROADMAP.md, CHANGELOG.md, social preview, screenshots, demo GIF or GitHub Releases. | Repo card, root |
| F23 | 🟡 | Issue forms cover only bug and feature (no task or documentation form). There is no Projects board, and status/priority labels are missing. | `.github/ISSUE_TEMPLATE/` |

### 2.4 Keep / Improve / Rewrite / Remove

| Decision | Items |
|---|---|
| **Keep** | Product docs (PRD, personas, workflows, NFRs, domain overview), ADR process, synthetic-data stance, event vocabulary, threshold rule cases, audit mapping cases, LICENSE / CoC / SECURITY / CONTRIBUTING |
| **Improve** | ADR set (supersede 002–006 and 009, add 013–018, move to `docs/decisions/`), runbooks (rewrite against the real stack), PR/issue templates (+ task and documentation forms), SECURITY.md (supported versions for v2), `.editorconfig`, README (Engineering Highlights, Current Limitations), repo card (description, topics, homepage, social preview) |
| **Rewrite** | All services, which are consolidated into 6 contexts with a modern domain model; messaging (Wolverine + outbox/inbox); gateway → YARP BFF with real OIDC; SPA; tests (integration, contract, E2E); observability; all architecture docs (to describe the real system); delivery tracking (Markdown epics → GitHub Issues) |
| **Remove** | Hand-rolled RabbitMQ publisher and consumer, mock-auth middleware, in-memory audit and read-model stores, `tools/db-migrator`, `docker-compose.yml` (replaced by the Aspire AppHost), Serilog (replaced by native OTel logging), empty `deploy/helm`, `infra/terraform`, `tests/contract` and `tests/integration` folders, Vite template assets, compliance comment boilerplate and its catalog, Cosmos DB / Azure Health Data Services / AKS-first designs (descoped or moved to stretch), `docs/delivery/epics/*` (archived) |

---

## 3. Target Architecture (v2)

### 3.1 Service decomposition: from 10 deployables to 7

| v2 service (bounded context) | Replaces (v0.6) | Owns | Why merged or split |
|---|---|---|---|
| **care-management** | Case Service + Care Plan Service | Cases, care plans, milestones, templates | Same lifecycle. Plan activation becomes a local transaction instead of an event hop. |
| **monitoring** | Observation Service + Care-Gap Engine | Observations, rules, alerts | Ingestion and rule evaluation always run together. The milestone scan uses a local projection instead of HTTP polling. |
| **coordination** | Task Service + Appointment Service | Tasks, appointments, SLAs | Both are coordinator work items with the same actors and queries. |
| **notifications** | Notification Service | Notification rules, delivery, in-app inbox, real-time push | Generic subdomain with different scaling and delivery concerns. |
| **audit** | Audit Service | Tamper-evident audit log, access audit | A compliance boundary with its own store and permissions. |
| **insights** | Reporting Service | Dashboard and timeline projections | A CQRS read side that can be rebuilt from events. |
| **bff** | Gateway | OIDC session, YARP routing, SPA hosting, SignalR | Same-origin BFF per the IETF OAuth 2.0 for Browser-Based Apps guidance. |

The contexts communicate **asynchronously only**, using integration events carried through an outbox. Each context keeps local projections of the data it needs (event-carried state transfer). Synchronous calls are allowed only BFF → service.

### 3.2 Technology stack (versions verified 2026-12-02)

| Layer | v0.6 | v2 target | Notes |
|---|---|---|---|
| Runtime | .NET 9 (EOL) | **.NET 11 / C# 15** | Latest, STS (24 months). Fallback: .NET 10 LTS, decided in ADR-015. |
| Orchestration | docker-compose + manual | **Aspire 17.x** AppHost + ServiceDefaults | One command runs everything locally. Dashboard, service discovery, `aspire deploy` deployment (ADR-017). |
| API | Minimal APIs, inline validation | Minimal APIs + endpoint groups, built-in validation, **OpenAPI 3.x + Scalar**, API versioning, RFC 9457 ProblemDetails | Vertical slices per feature |
| Domain | Anemic entities | Aggregates with explicit state machines; C# 15 union types / closed hierarchies for results | No MediatR (it is now commercially licensed) |
| Data | SQL Server 2022, EF Core 9 | **PostgreSQL 18** (database per service), **EF Core 11** + Npgsql | Also replaces Cosmos DB for read models and audit |
| Messaging | Hand-rolled RabbitMQ | **Wolverine** (MIT) + EF Core **transactional outbox/inbox**, **Azure Service Bus** (emulator locally) | MassTransit v9 is now commercial (ADR-016) |
| Identity | Mock middleware | **OIDC BFF** (cookie session), **Keycloak** locally, **Microsoft Entra External ID** in Azure; JWT validation in every service | Zero trust between BFF and services |
| Gateway | Hand-rolled `HttpClient` proxy | **YARP** inside the BFF | Rate limiting, security headers |
| Real-time | None | **SignalR** via the BFF | Live alerts, tasks and dashboard |
| Observability | Serilog + console OTel | **OpenTelemetry** logs/metrics/traces → Aspire dashboard / **Azure Monitor** | Trace context propagated through messages |
| Frontend | React 19.2, TS 5.9, Tailwind 3, React Router | **React 19.3 + React Compiler, TypeScript 7, Vite 8, Tailwind CSS 4.3, TanStack Router/Query/Table, shadcn/ui, React Hook Form + Zod**, pnpm | Typed client generated from OpenAPI |
| Testing | xUnit 2 unit tests only | **xUnit v3**, Aspire.Hosting.Testing / Testcontainers, Verify snapshots, ArchUnitNET, **Vitest 5 + RTL + MSW**, **Playwright**, axe, **k6** | Test pyramid with contract snapshots |
| CI/CD | None | **GitHub Actions**: build/test/coverage, CodeQL, dependency review, gitleaks, Trivy, SBOM + provenance attestations, Dependabot (NuGet, npm, Actions, Docker), OpenSSF Scorecard, release-please; **OIDC → `aspire deploy`** | No long-lived cloud secrets |
| Hosting | Planned AKS | **Azure Container Apps** (scale-to-zero), PostgreSQL Flexible Server, Service Bus, Key Vault, managed identity | AKS / Kubernetes moves to stretch M9 (ADR-017) |
| Interop | Planned Azure FHIR service | **FHIR R4 facade with the Firely SDK** (stretch M9) | No paid FHIR service needed |
| Diagrams | Mermaid in Markdown | **Archify** sources in `docs/diagrams/`, exported to HTML/PNG/video | As required for final artifacts |

### 3.3 Cross-cutting engineering standards

- **Trunk-based development**, short-lived branches, Conventional Commits, squash merges, protected `master` with required checks.
- **Definition of Done:** tests at the right level, OpenAPI and contract snapshots updated, docs and ADRs updated, no warnings, a11y checks pass, telemetry present, no secrets, and the issue's acceptance criteria are ticked.
- **Security baseline:** OWASP ASVS L2 checklist, a STRIDE threat model, passwordless (managed identity) cloud access, least privilege at the DB level (the audit role is append-only), and a PHI-minimized event contract policy.
- **Quality gates:** `TreatWarningsAsErrors`, analyzers, `dotnet format --verify-no-changes`, ESLint/Prettier, coverage reported per PR, and architecture tests for module boundaries.

---

### 3.4 Test strategy: every test type, and where it runs

| Test type | Tooling | Scope / what it proves | Gate |
|---|---|---|---|
| **Unit (domain)** | xUnit v3, Shouldly | Aggregates, state machines, rules, value objects | PR, ≥ 80 % line coverage on `*.Domain` |
| **Property-based** | CsCheck | Threshold/trend rules, state-machine invariants, pagination cursors | PR |
| **Component / API** | `WebApplicationFactory` + Testcontainers PostgreSQL | Endpoint validation, ProblemDetails, authZ policies, 409 transitions | PR |
| **Integration (messaging)** | Wolverine tracking + Service Bus emulator / Aspire.Hosting.Testing | Outbox/inbox, duplicate delivery, retry → DLQ, trace propagation | PR |
| **Migration** | Testcontainers PostgreSQL | Migrations apply to an empty DB, are idempotent, and the model matches the snapshot | PR |
| **Contract** | Verify snapshots of OpenAPI + integration-event JSON Schemas; compatibility checker | No breaking API or event change without a version bump | PR |
| **Architecture** | ArchUnitNET | Context isolation, Domain ↛ Infrastructure, no cross-context references | PR |
| **Authorization matrix** | xUnit theory over persona × endpoint | Every endpoint enforces the documented RBAC | PR |
| **Frontend unit/component** | Vitest 5 + React Testing Library + MSW | Components, hooks, forms, error states | PR, ≥ 70 % on `src/features` |
| **Visual regression** | Storybook + Playwright screenshots | Design-system and key screens | PR (UI paths) |
| **Accessibility** | axe-core (Vitest + Playwright) | WCAG 2.2 AA on every route | PR |
| **End-to-end** | Playwright against Aspire | 5 core demo journeys per persona | PR (smoke) + nightly (full) |
| **Post-deploy smoke** | Playwright `@smoke` + HTTP health probes | A deployed environment works | CD, blocks promotion |
| **Performance / load** | k6 | Observation ingestion p95, dashboard p95 budgets | Nightly + pre-release |
| **Resilience / chaos** | Fault injection (Polly chaos strategies, container stop) | Broker outage, DB restart, circuit breaker, DLQ replay | Pre-release |
| **Security (SAST/DAST/SCA)** | CodeQL, ZAP baseline, dependency review, Trivy, gitleaks | No high/critical findings | PR + nightly |
| **Mutation** | Stryker.NET (domain), StrykerJS (features) | Test-suite effectiveness, score ≥ 60 % on domain | Weekly |
| **Synthetic monitoring** | Azure Monitor standard availability test | Demo site uptime | Continuous |

A `docs/testing/test-strategy.md` describes the pyramid, naming (`Method_State_Expected`), fixtures, synthetic test data builders and flaky-test policy. Coverage aims to be useful, not 100 %.

### 3.5 Portfolio presentation standards

- **Positioning statement** (what, who, problem, why technically interesting, what makes it different). It is reused in the README, the repo description, LinkedIn, the CV and recruiter messages.
- **Repo card:** a clear description, topics (`dotnet`, `aspire`, `react`, `typescript`, `microservices`, `event-driven`, `healthcare`, `fhir`, `azure`, `opentelemetry`, `ddd`, `cqrs`), the demo URL as homepage, and a social preview image.
- **Root files:** README (badges, Why, Features, Demo GIF, Architecture, Getting Started, Engineering Highlights, Current Limitations), LICENSE (MIT, kept), ROADMAP.md (Now/Next/Later), CHANGELOG.md (Keep a Changelog, generated by release-please), CONTRIBUTING, CODE_OF_CONDUCT, SECURITY.
- **Docs layout:** `docs/architecture/01-system-context … 05-quality-attributes` (C4), `docs/decisions/` (ADRs), `docs/images/`, `docs/diagrams/` (Archify), `docs/testing/`, `docs/runbooks/`.
- **Workflow:** issue first → branch `feature/<issue>-slug` → small PR (100–400 lines) with `Closes #n` → CI green → squash merge with a Conventional Commit title. A **ruleset** on `master` requires a PR, status checks, linear history and conversation resolution, and blocks force pushes and deletion.
- **Releases:** SemVer. A pre-release ships at every milestone (`v2.0.0-alpha.N` for M1–M6, `-beta.N` for M7, `-rc` / `v2.0.0` for M8), with human-readable notes and known limitations.
- **Security features:** Dependabot alerts and security updates, secret scanning with push protection (already on), CodeQL, private vulnerability reporting, OpenSSF Scorecard badge.
- **Community:** a handful of genuinely small `good first issue` items, and a Projects board (Backlog → Ready → In Progress → Review → Done).

## 4. Migration Strategy

1. **Freeze and tag the legacy version.** Tag `v0.6-legacy`, publish a GitHub release, and keep the code reachable.
2. **Build the platform beside the legacy code.** The Aspire AppHost initially orchestrates the legacy services too, so the app keeps working throughout.
3. **Walking skeleton first.** The BFF, identity and SPA shell, with their Azure templates and deploy pipeline, are in place **before** domain work starts (milestone M2). The Azure part is provided as a reference and verified locally and in CI; the project itself is not deployed to Azure ([Azure landing zone](../deployment/azure.md#a-reference-not-a-deployment)).
4. **Strangle one context at a time (M3 → M6).** Each context milestone ends with a *cutover* issue that switches the BFF routes to the v2 service and **deletes** the corresponding legacy projects and tests.
5. **Delete the remaining legacy code at launch (M8).** Remove the legacy shared libraries, compose file and archived docs, then cut **v2.0.0**.

Cutover progress against the v0.6 inventory (§2.1):

| Cutover | Legacy deleted | Still on legacy afterwards |
|---|---|---|
| [#68](https://github.com/artemsemdev/CareBridge/issues/68) care-management (M3) | Case Service, Care Plan Service, `CareBridge.CaseService.UnitTests`, their databases and migrator targets, AppHost resources, gateway routes (`/api/cases`, `/api/cases/{id}`, `/api/cases/{id}/care-plan`), the care-gap engine's milestone scan, the legacy case pages | Observation, Care-Gap, Task, Appointment, Notification, Audit and Reporting services and the gateway, with the per-case paths `/api/cases/{id}/observations\|alerts\|tasks\|appointments\|timeline\|audit`. Their consumers of case and care plan events get no events any more (known limitations in `.github/release-notes-template.md`) |
| [#76](https://github.com/artemsemdev/CareBridge/issues/76) monitoring (M4) | Observation Service, Care-Gap Engine, `CareBridge.CareGapEngine.UnitTests`, the legacy runner of the threshold catalog (`ThresholdEvaluatorCatalogTests`; the catalog stays, run by `Monitoring.Domain.Tests`), their databases and migrator targets, AppHost resources, gateway routes and clients (`/api/alerts...`, `/api/cases/{id}/observations\|alerts`), the legacy alerts page | Task, Appointment, Notification, Audit and Reporting services and the gateway, with `/api/tasks`, `/api/appointments`, `/api/dashboard`, `/api/audit` and the per-case paths `/api/cases/{id}/tasks\|appointments\|timeline\|audit`. Their consumers of observation and alert events get no events any more: no task or notification for an alert, no alert counts on the dashboard, no observation or alert entries in timelines and the audit log (known limitations in `.github/release-notes-template.md`) |
| [#83](https://github.com/artemsemdev/CareBridge/issues/83) coordination and notifications (M5) | Task, Appointment and Notification services, `CareBridge.TaskService.UnitTests`, `CareBridge.AppointmentService.UnitTests` (the task and appointment catalogs stay, run by `Coordination.Domain.Tests`), their databases and with them the legacy SQL Server, `tools/db-migrator` and the Compose SQL Server, AppHost resources, gateway routes and clients (`/api/tasks...`, `/api/appointments...`, `/api/cases/{id}/tasks\|appointments`), the legacy tasks page | Audit and Reporting services and the gateway, with `/api/dashboard`, `/api/audit` and the per-case paths `/api/cases/{id}/timeline\|audit`, over RabbitMQ only. No legacy service publishes any more, so they receive no events at all: no task, appointment or notification entries in the audit log and timelines, no task or appointment counts on the dashboard (known limitations in `.github/release-notes-template.md`) |
| [#89](https://github.com/artemsemdev/CareBridge/issues/89) audit and insights, the last cutover (M6) | Audit and Reporting services, `CareBridge.AuditService.UnitTests`, `CareBridge.ReportingService.UnitTests` and `CareBridge.Contracts.UnitTests`, the legacy runner of the audit-mapper catalog (`AuditEventMapperCatalogTests`; the audit catalogs stay, run by `Audit.Domain.Tests` and `Audit.Integration.Tests`), the legacy gateway, `Shared.Contracts` and `Shared.Infrastructure` with their remaining tests (`BuildingBlocks.Observability.Tests/Legacy`), the legacy SPA (`src/web/carebridge-ui`), `docker-compose.yml` and `.env.example`, RabbitMQ and the rest of the legacy stack in the AppHost, the BFF's legacy routes (`/api/dashboard`, `/api/cases/{id}/timeline\|audit`) and its `/legacy/` route, the legacy E2E tests, the `legacy-web` CI job, the compliance comment boilerplate and the comment-standards docs | Nothing. The solution contains only v2 projects, and the architecture tests fail if a legacy project comes back |

Data migration is not needed because all data is synthetic and the generator reseeds it. This is stated explicitly in ADR-013.

---

## 5. Delivery Plan

Sizes (AI-assisted ideal days): **S** ≤ 0.5 · **M** ≈ 1–2 · **L** ≈ 2–4. The calendar assumes one developer at ~4 focused days per week and a light holiday period (2026-12-21 → 2027-01-01).

| Milestone | Goal / exit criteria | Issues | Effort (days) | Due |
|---|---|---|---|---|
| **M0 · Discovery & Decisions** | Legacy tagged, credential fixed, positioning, ADRs 013–019, ruleset, board, baseline Archify | 14 | ≈ 10 | 2026-12-18 |
| **M1 · Platform Foundation** | .NET 11 + Aspire, data/messaging/API/telemetry/test building blocks, CI + security gates, release automation | 13 | ≈ 23 | 2027-02-12 |
| **M2 · Walking Skeleton** | OIDC personas → BFF → SPA shell → service, all test harnesses, Azure templates and deploy pipeline (a reference, verified locally, not deployed) | 13 | ≈ 25.5 | 2027-03-26 |
| **M3 · Care Management** | Intake and care plans end-to-end; legacy Case/CarePlan deleted | 8 | ≈ 12.5 | 2027-04-16 |
| **M4 · Monitoring & Care Gaps** | Observations, rules + trend rule, alerts, simulator; legacy Observation/CareGap deleted | 8 | ≈ 12.5 | 2027-05-07 |
| **M5 · Coordination & Notifications** | Tasks, appointments, notifications, real-time UI; legacy services deleted | 7 | ≈ 10 | 2027-05-28 |
| **M6 · Audit & Insights** | Tamper-evident audit, access audit, persistent projections; all legacy code deleted | 6 | ≈ 11 | 2027-06-18 |
| **M7 · Production Hardening** | E2E, k6, chaos, threat model + ZAP, WCAG 2.2 AA, mutation, SLOs, cost guardrails, runbooks | 9 | ≈ 13 | 2027-07-16 |
| **M8 · Portfolio Launch** | Demo data/experience, Archify diagrams + story video, docs/README/case study, **v2.0.0** | 15 | ≈ 20 | 2027-08-20 |
| **M9 · Stretch** | FHIR R4 intake/export, Kubernetes on kind | 3 | ≈ 6 | 2027-09-10 |

**Critical path:** M0 ADRs → M1 messaging + data + API building blocks → M2 identity/BFF + Azure pipeline → M3 → M4 → M5 → M6 → M8 launch.
**Parallelizable:** the frontend foundation (M2) runs alongside the BFF; M7 hardening items can start as soon as the related context lands; Archify setup (M8) can start any time after M0.

**Scope cut line**, if the timeline slips: P2 issues and all of M9 go first, then the k6/resilience work in M7. P0/P1 issues in M0–M6 and M8 make up the v2.0.0 minimum.

---

## 6. Risks and Mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| Credential from v0.6 remains in git history | Secret scanners flag it; looks careless | Rotate the dev password, gitleaks history scan, document the decision (no history rewrite for a dev-only value) |
| .NET 11 is STS (supported until ~Nov 2028) | An upgrade is needed within 2 years | ADR-015 version policy plus Dependabot. The .NET 10 LTS fallback is documented. |
| Wolverine learning curve or lock-in | Messaging delays M1 | Time-boxed spike in M0 (ADR-016); thin `IIntegrationEventPublisher` seam; contract tests. |
| Azure cost of an always-on demo | Ongoing spend | Container Apps scale-to-zero, Burstable PostgreSQL, budget alerts, a scheduled stop, and a teardown workflow. |
| Scope creep (FHIR, AI, Kubernetes) | Launch slips | Stretch work is isolated in M9; the cut line above applies. |
| Solo-developer bus factor | Stalls | Small issues with explicit acceptance criteria, ADRs, and Archify diagrams that keep the context recoverable. |
| Docs drift again | Credibility | Diagrams-as-code in CI, a "docs updated" DoD gate, and the docs site built from the repo. |
| Archify skill changes upstream | Diagram regeneration breaks | Pin the version, commit both the JSON sources and the rendered HTML/PNG, and run `archify doctor` in CI. |

---

## 7. Archify Diagram Plan

The diagrams live in `docs/diagrams/` as Archify JSON sources plus rendered HTML. The README and docs site use PNG/WebP exports. Architecture Diagnosis supports JS/TS but not C#, so it runs on the SPA, and .NET boundaries are enforced by ArchUnitNET tests instead.

| Diagram | Archify type | Milestone |
|---|---|---|
| v0.6 as-is architecture + SPA Architecture Diagnosis (the "before") | architecture + code analysis | M0 |
| v2 system context and container architecture | architecture | M8 |
| Azure deployment topology (ACA, PostgreSQL, Service Bus, Key Vault, Monitor) | architecture | M8 |
| Discharge → care plan activation | sequence | M8 |
| Observation → alert → task → notification → dashboard | sequence + dataflow | M8 |
| Integration event choreography across contexts | dataflow | M8 |
| Case, care plan, alert, task and appointment state machines | lifecycle | M8 |
| Data model per service | ERD | M8 |
| Coordinator daily workflow | workflow | M8 |
| Repository and solution structure | tree | M8 |
| Rewrite roadmap v0.6 → v2.0 | timeline | M8 |
| Request latency breakdown from a real trace | waterfall | M8 |
| v2 SPA Architecture Diagnosis (the "after") + guided Story video of the demo | code analysis + story video | M8 |

---

## 8. Scope of Work

The detailed scope lives in GitHub Issues. Each issue contains context, scope, acceptance criteria, dependencies, size and priority. Start with the pinned **CareBridge v2 Rewrite Program** issue, which links the 10 epics. Each epic lists its sub-issues.

Labels: `type:*`, `area:*`, `ctx:*` (bounded context), `priority:P0–P2`, `size:S/M/L`, `legacy-removal`, `rewrite-v2`.

### Issue index

Program issue: [#10](https://github.com/artemsemdev/CareBridge/issues/10) (pinned).

| Epic | Milestone | Issues |
|---|---|---|
| [#11](https://github.com/artemsemdev/CareBridge/issues/11) | M0 · Discovery & Decisions | #21–#34 |
| [#12](https://github.com/artemsemdev/CareBridge/issues/12) | M1 · Platform Foundation | #35–#47 |
| [#13](https://github.com/artemsemdev/CareBridge/issues/13) | M2 · Walking Skeleton | #48–#60 |
| [#14](https://github.com/artemsemdev/CareBridge/issues/14) | M3 · Care Management | #61–#68 |
| [#15](https://github.com/artemsemdev/CareBridge/issues/15) | M4 · Monitoring & Care Gaps | #69–#76 |
| [#16](https://github.com/artemsemdev/CareBridge/issues/16) | M5 · Coordination & Notifications | #77–#83 |
| [#17](https://github.com/artemsemdev/CareBridge/issues/17) | M6 · Audit & Insights | #84–#89 |
| [#18](https://github.com/artemsemdev/CareBridge/issues/18) | M7 · Production Hardening | #90–#98 |
| [#19](https://github.com/artemsemdev/CareBridge/issues/19) | M8 · Portfolio Launch | #99–#113 |
| [#20](https://github.com/artemsemdev/CareBridge/issues/20) | M9 · Stretch | #114–#116 |
