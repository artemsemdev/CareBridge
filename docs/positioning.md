# CareBridge Positioning

| | |
|---|---|
| **Status** | Current for `v2.1.0` (M9 · Stretch done); first drafted in M0 ([#23](https://github.com/artemsemdev/CareBridge/issues/23)), refreshed for v2 in [#109](https://github.com/artemsemdev/CareBridge/issues/109) and for M9 at `v2.1.0` |
| **Last updated** | 2026-12-06 |
| **Applies to** | `master`: the v2 code. The v0.6 code was deleted at the last cutover ([#89](https://github.com/artemsemdev/CareBridge/issues/89)); the tag `v0.6-legacy` keeps it |
| **Reused in** | GitHub "About" card, README, LinkedIn, CV, recruiter messages |

This document is the single source for how CareBridge describes itself. Every other place that describes the project
(README, repo card, profiles, CV) should copy from here, not paraphrase. The story behind it is the
[case study](case-study.md).

**Honesty rule:** describe what exists today in the present tense. Describe anything else as "planned". Never list a
capability, cloud service or standard that is not in the code without marking it as planned. In particular: CareBridge
is **not deployed** (the Azure templates are a reference, verified locally and in CI), it is a **solo** project, and it
runs on **synthetic data** only. A blurb that implies a live Azure system, a team or real patients is wrong.

---

## 1. Reality check: v0.6, v2 today, and what is not built

| Area | v0.6 (deleted, tag `v0.6-legacy`) | v2 today (`master`) |
|---|---|---|
| Product workflow | Intake, care plans and milestones, observations, care-gap alerts, tasks, appointments, notifications, dashboard, timeline, audit view, on synthetic data | The same workflow on a rebuilt domain model, for four synthetic personas with role-based access, a one-click persona sign-in, a product tour and a synthetic data generator |
| Backend | 9 Minimal API services and a gateway on .NET 9, EF Core on SQL Server | 6 bounded-context services and a YARP BFF on .NET 11 and Aspire 17, EF Core on PostgreSQL 18, one database per context |
| Messaging | RabbitMQ through a hand-rolled client, best-effort publish | Wolverine with a transactional outbox and durable inbox over Azure Service Bus (the emulator locally), retries, dead letters and a replay tool |
| Read side and audit | In memory | Persistent insights projections rebuilt from an event archive; an append-only, hash-chained audit log |
| Identity | A mock principal in the gateway | OIDC BFF with a cookie session, Keycloak locally, Entra External ID in the Azure templates, JWT validation per context audience |
| Observability | OpenTelemetry to the console, a correlation id | OpenTelemetry logs, metrics and traces, W3C trace context across HTTP and messages, the Aspire dashboard; Azure Monitor in the templates |
| Frontend | React 19, Tailwind 3, 6 pages, no tests | React 19, TypeScript, Tailwind 4, TanStack Router and Query, clients generated from OpenAPI, Storybook |
| Tests | 140 unit tests | 18 test types defined, 16 of them running in CI ([test strategy](testing/test-strategy.md#3-test-type-matrix)) |
| CI/CD and hosting | None; Docker Compose | GitHub Actions with security gates (CodeQL, dependency review, gitleaks, Trivy), signed images with SBOMs; Azure Container Apps Bicep generated from the AppHost, **never deployed**; a Helm chart generated from the same AppHost, smoke-tested on kind in CI only |
| Interoperability | FHIR described in the docs (Azure Health Data Services), never built | A FHIR R4 facade with the Firely SDK: intake of a discharge Bundle and a read-only export of care plans, tasks and readings, with no FHIR store ([ADR-022](decisions/022-fhir-r4-facade-with-the-firely-sdk.md)) |
| Process | 12 ADRs, PRD, personas, NFRs | GitHub issues with acceptance criteria, ADR-013 to ADR-022, a ruleset on `master`, Conventional Commits, a pre-release per milestone, Archify diagrams, a documentation site |

**Not built, so never claim it:** a hosted demo or any Azure deployment; AKS or any hosted Kubernetes cluster (the Helm
chart runs only on a throwaway kind cluster in CI); a FHIR server or store, SMART on FHIR or a machine FHIR client (the
FHIR R4 facade does discharge intake and a read-only export through the BFF, with a signed-in session); Cosmos DB and
Azure Health Data Services (descoped); real patient data, certification, multi-tenancy (not planned).

---

## 2. The five positioning questions

### 2.1 What does it do?

CareBridge coordinates the first 30 days after a patient leaves the hospital. A discharge creates a case. The case gets a
care plan with time-boxed milestones. Home-monitoring readings flow in, and rules (thresholds and a weight-gain trend)
raise care-gap alerts for abnormal values or missed milestones. Alerts become coordinator tasks with SLAs, appointments
and notifications, pushed live to the browser. A dashboard, a per-case timeline and a tamper-evident audit log show who
did what and when.

All data is synthetic. CareBridge is not an EHR, a medical device or a certified clinical system.

### 2.2 Who is it for?

- **Product users (fictional, synthetic):** Cora the care coordinator, Dr. Lee the clinician, Omar the operations
  manager and Ava the auditor ([ADR-018](decisions/018-identity-oidc-bff.md)).
- **Real audience of the repository:** engineering and hiring managers, staff and principal engineers, architects and
  potential clients who want to see how the author assesses a system, decides, builds, tests, secures and documents it,
  and runs a rewrite.

### 2.3 What problem does it solve?

The weeks after discharge are when follow-up breaks down: missed appointments, unnoticed bad readings, outreach that
never happens. CareBridge puts that window into one event-driven workflow, so a risk becomes a task with an owner and a
deadline, and every step is traceable.

For the repository's real audience, it solves a different problem: most portfolio projects are either a CRUD demo or a
slide deck of buzzwords. CareBridge is a bounded, believable domain deep enough to show real architecture trade-offs, and
small enough that every claim can be checked in the code.

### 2.4 Why is it technically interesting?

- **Event-driven bounded contexts that are enforced, not just drawn.** Six contexts own their data and talk only through
  integration events with a transactional outbox and inbox; architecture tests fail the build on a cross-context
  reference or an HTTP call between contexts.
- **Healthcare-shaped requirements in code.** PHI-free event contracts checked by a test, permissions per endpoint
  checked for every persona, an append-only hash-chained audit log, and a hard synthetic-data boundary
  ([ADR-010](decisions/010-synthetic-data-only.md)).
- **Measured quality.** k6 budgets on a CI runner, a trace of one reading through every context, an 83 % mutation score
  on the domain, an OWASP ASVS level 2 self-assessment and a WCAG 2.2 AA audit, each with its method written down.
- **A real migration, not a greenfield.** A strangler-fig rewrite of a working .NET 9 system to .NET 11 and Aspire,
  10 deployables to 7, one context at a time, with the legacy code deleted at each cutover.
- **Explicit trade-offs.** Each major choice is an ADR that names what was rejected and why (MassTransit and Duende BFF
  for their licenses, AKS for cost and operations, a 100 % coverage mandate for its low value).

### 2.5 What makes it different from a normal pet project?

- **It is honest about its state.** The rewrite started with a written assessment of 23 findings against v0.6, the first
  being that its docs described a system that did not exist. The v2 docs cite the files they describe, and the README
  lists the current limitations.
- **It is run like a product team's codebase.** Issues with acceptance criteria, sizes and priorities; ADRs; a ruleset on
  `master`; squash merges with Conventional Commits; a release per milestone with known limitations in its notes.
- **Testing and security are designed per layer.** Every test type has a tool, a location and a gate; security scans run
  on every pull request.
- **Before/after evidence.** The [case study](case-study.md) shows the v0.6 baseline, the decisions, the delivery and the
  metrics, so a reviewer sees judgment over time, not only a final snapshot.

---

## 3. One-sentence description (GitHub "About" field)

**Use now** (proposed in #107 with the README rewrite, 155 characters; every v2 context is rewritten, and the Azure
templates are a reference that is never deployed, so they are "templates", not a deployment):

> Post-discharge care coordination on synthetic data: event-driven .NET 11 bounded contexts on Aspire, a BFF and a React SPA, Azure Container Apps templates.

**Until #107** (M0, 138 characters):

> Post-discharge care coordination platform on synthetic data: .NET microservices + React. Rewrite to .NET 11, Aspire and Azure in progress.

**Homepage:** the documentation site, <https://artemsemdev.github.io/CareBridge/> (#108). There is no hosted demo: the
Azure templates are never deployed.

---

## 4. Engineering-angle sentence

> Built as a production-style open-source project: ADR-driven architecture, six event-driven .NET 11 bounded contexts with
> a transactional outbox, an OIDC backend-for-frontend, end-to-end OpenTelemetry, 18 test types from domain unit tests to
> Playwright and k6, CI security gates, and Azure Container Apps templates generated from the Aspire AppHost.

---

## 5. GitHub topics

Proposed in #107 (20 of GitHub's 20-topic limit): the M0 set without `azure`, plus the v2 building blocks that exist in
the code.

```
dotnet  csharp  aspnet-core  aspire  microservices  event-driven  ddd  cqrs
wolverine  postgresql  azure-service-bus  azure-container-apps  bicep
react  typescript  opentelemetry  healthcare  care-coordination  synthetic-data  portfolio
```

**Left out on purpose:** `fhir` and `kubernetes`, held back until M9 delivered them ([#114](https://github.com/artemsemdev/CareBridge/issues/114),
[#116](https://github.com/artemsemdev/CareBridge/issues/116)); adding them now means dropping two of the 20 above.
Also left out: `aks`, `cosmos-db` and `rabbitmq` (not in the code);
`azure` alone (it would suggest a deployment; `azure-container-apps` and `bicep` say what exists).

---

## 6. Career assets

Copy these as they are. They contain no personal details on purpose; add the author's name and links where the channel
needs them. Every number is backed by the evidence listed under the blurbs; update both together.

### 6.1 Elevator pitch (one paragraph)

> CareBridge is an open-source care coordination platform for the first 30 days after a hospital discharge, built on
> synthetic data. I found that its first version's documentation described a system that didn't exist: no
> authentication, an in-memory audit trail, messaging that lost events, an unsupported runtime. So I wrote a 23-finding
> assessment and ten ADRs, and rewrote it incrementally as a strangler fig: ten .NET 9 deployables became six
> event-driven bounded contexts and a backend-for-frontend on .NET 11 and Aspire, one context at a time, each cutover
> deleting the code it replaced. Today it has a transactional outbox, OIDC with no tokens in the browser, a hash-chained
> audit log, 18 kinds of tests with an 83 % mutation score, and docs where every claim links to the code that backs it.

### 6.2 CV bullets

**Short:**

> Designed and built CareBridge, an open-source post-discharge care coordination platform: six event-driven .NET 11
> bounded contexts on Aspire, a YARP BFF with OIDC and a React/TypeScript SPA, on synthetic data.

**Strong** (outcomes and numbers):

> Rewrote a 10-service .NET 9 system into 6 bounded contexts and a BFF on .NET 11 and Aspire: transactional outbox and
> inbox over Azure Service Bus, OIDC with no tokens in the browser, a hash-chained audit log; raised testing from 140 unit
> tests to 18 test types (domain line coverage 99 %, mutation score 83 %) and met every k6 budget in CI
> (200 readings/s; ingestion, dashboard and case-list p95 under 50 ms).

**Leadership** (technical leadership of a solo project; no team is implied):

> Led the v0.6 → v2 rewrite of CareBridge end to end: wrote the technical assessment (23 findings across security,
> reliability and docs accuracy), recorded ten ADRs with rejected alternatives, planned 10 milestones as GitHub issues
> with acceptance criteria, and delivered all ten as a strangler fig on trunk, with a release per milestone
> and the legacy code deleted at each of four cutovers.

### 6.3 LinkedIn project blurb

> **CareBridge: post-discharge care coordination (open source, synthetic data)**
>
> A reference implementation of a healthcare workflow: a discharge opens a case, home readings are checked against
> rules, and risks become alerts, tasks and notifications, pushed live to the browser. Six event-driven bounded contexts
> on .NET 11 and Aspire with a transactional outbox over Azure Service Bus, an OIDC backend-for-frontend, a React and
> TypeScript SPA, OpenTelemetry tracing across every hop, and Azure Container Apps templates generated from the AppHost.
>
> The interesting part is the rewrite: I assessed the first version against its own documentation, found 23 gaps, and
> rebuilt it one bounded context at a time, with ADRs, a release per milestone and 18 kinds of automated tests. The case
> study walks through the findings, the decisions and the before/after metrics.

### 6.4 Recruiter message paragraph

> For a concrete example of how I work, have a look at CareBridge, an open-source care coordination platform I designed
> and built. Its case study shows the part I'd most like to discuss: I assessed the first version, found that its
> documentation promised far more than the code did, and led an incremental rewrite to .NET 11, Aspire and an
> event-driven architecture, with each decision recorded as an ADR and each claim backed by a test or a measurement. It
> runs locally with one command on synthetic data; the Azure templates are included but not deployed.

### 6.5 LinkedIn headline line

> Built CareBridge: an open-source, event-driven .NET 11 care coordination platform, rewritten from v0.6 as a strangler fig

### 6.6 Evidence behind the numbers

| Claim | Evidence |
|---|---|
| 10 deployables → 6 bounded contexts and a BFF | [Case study §7](case-study.md#7-metrics), [ADR-014](decisions/014-right-sized-service-decomposition.md) |
| 23 findings | [Rewrite plan §2.3](v2/rewrite-plan.md#23-findings) |
| Ten ADRs (ADR-013 to ADR-022) | [Decisions](decisions/README.md) |
| 10 milestones planned and all ten (M0–M9) delivered, a release per milestone, four cutovers | [Case study §4](case-study.md#4-how-it-was-delivered), [releases](https://github.com/artemsemdev/CareBridge/releases) (M0 had no release; `v2.0.0` closes M8, `v2.1.0` M9) |
| 140 unit tests → 18 test types | [Rewrite plan §2.1](v2/rewrite-plan.md#21-inventory), [test strategy §3](testing/test-strategy.md#3-test-type-matrix) (16 of the 18 run in CI) |
| Domain line coverage 99 % | 98.7–99.8 % per domain project in CI ([case study §7](case-study.md#7-metrics)) |
| Mutation score 83 % | 83.2 % of 1,924 mutants ([test strategy §4.5](testing/test-strategy.md#45-mutation-testing)) |
| 200 readings/s; ingestion, dashboard and case-list p95 under 50 ms | Ingestion p95 41 ms, dashboard p95 23 ms, case list p95 13 ms on a GitHub runner ([quality attributes](architecture/05-quality-attributes.md#measured)) |
| No tokens in the browser | [ADR-018](decisions/018-identity-oidc-bff.md), [`SessionTests`](../tests/Bff.Tests/SessionTests.cs) |

Add the current release ("released as v2.1.0") where it helps, and keep "not deployed" until the project is.

---

## 7. Social preview image

- Source: [`docs/images/social-preview.svg`](images/social-preview.svg)
- Upload: [`docs/images/social-preview.png`](images/social-preview.png) (1280 × 640, GitHub's recommended size)

The image shows the project name, the tagline "Post-discharge care coordination, the first 30 days after hospital
discharge", stack keywords, and a status line: "v2 rewrite in progress" until #107, then
"v2 · .NET 11 · Aspire · Azure Container Apps templates". Render the PNG again after every change to the SVG.

The PNG is uploaded manually in **Settings → General → Social preview**; GitHub has no API for it.
