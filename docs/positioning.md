# CareBridge Positioning

| | |
|---|---|
| **Status** | Draft for review (issue #23, milestone M0 · Discovery & Decisions) |
| **Last updated** | 2026-12-02 |
| **Applies to** | `v2` rewrite in progress; the `v0.6` codebase it started from is deleted since #89 (tag `v0.6-legacy`) |
| **Reused in** | GitHub "About" card, README, LinkedIn, CV, recruiter messages |

This document is the single source for how CareBridge describes itself. Every other place that describes the project (README, repo card, profiles) should copy from here, not paraphrase.

> **Snapshot of 2026-12-02 (M0).** Since then the v2 contexts replaced every v0.6 service, and the last cutover
> ([#89](https://github.com/artemsemdev/CareBridge/issues/89)) deleted the v0.6 code: the gateway, the services, RabbitMQ,
> Docker Compose and the v0.6 SPA. The "Today (`v0.6`)" column and the topic statuses below describe the code as it
> was then; refresh them before reusing any of this text.

**Honesty rule:** describe what exists today in the present tense. Describe the v2 target as "in progress" or "planned" until it ships. Never list a capability, cloud service or standard that is not in the code yet without marking it as planned.

---

## 1. Reality check: what exists today vs. what is planned

| Area | Today (`v0.6`, .NET 9) | v2 target (in progress, `v2.0.0` planned for 2027) |
|---|---|---|
| Product workflow | Intake, care plans and milestones, observations, care-gap alerts, tasks, appointments, notifications, dashboard, case timeline, audit view, all on synthetic data | Same workflow, rebuilt on a cleaner domain model, plus a guided live demo with persona logins |
| Backend | 9 ASP.NET Core Minimal API services + 1 gateway, EF Core / SQL Server, database per service | 6 bounded-context services + a YARP BFF on .NET 11 / C# 15 and Aspire 17, PostgreSQL per service |
| Messaging | RabbitMQ through a hand-rolled publisher/consumer, best-effort publish | Wolverine with a transactional outbox/inbox, Azure Service Bus (emulator locally), dead-letter handling |
| Read side | Reporting read models and audit trail (in memory) | Persistent CQRS projections, tamper-evident audit log |
| Identity | Mock principal in the gateway (no real authentication) | OIDC BFF with cookie session, Keycloak locally, Microsoft Entra External ID in Azure, JWT validation in every service |
| Observability | OpenTelemetry (console exporter), Serilog, health checks, resilience handlers, correlation IDs | OpenTelemetry logs/metrics/traces to the Aspire dashboard and Azure Monitor, trace context through messages |
| Frontend | React 19, TypeScript, Tailwind 3, React Query | React 19.3, TypeScript 7, Tailwind 4, TanStack, typed client generated from OpenAPI |
| Tests | 140 unit tests | Unit, property-based, API, messaging integration, contract, architecture, a11y, E2E (Playwright), load (k6), mutation |
| CI/CD and hosting | None; local Docker Compose only | GitHub Actions with security gates (CodeQL, gitleaks, Trivy, SBOM), OIDC to Azure, Azure Container Apps |
| Interoperability | FHIR-aligned concepts in the docs only | FHIR R4 facade (stretch milestone M9, may be cut) |
| Process | 12 ADRs, PRD, personas, workflows, NFRs, runbooks | GitHub Issues with acceptance criteria, ADRs 013–019, protected trunk, Conventional Commits, release-please, Archify diagrams |

AKS, Cosmos DB and Azure Health Data Services were part of the v0.6 design docs and are **not** built. v2 replaces them with Azure Container Apps and PostgreSQL. Kubernetes and FHIR move to the stretch milestone. None of them should appear in a description of the project as if they existed.

---

## 2. The five positioning questions

### 2.1 What does it do?

CareBridge coordinates the first 30 days after a patient leaves the hospital. A discharge creates a case. The case gets a care plan with time-boxed milestones (outreach within 48 hours, medication review within 72 hours, follow-up visit within 7 days). Home-monitoring readings flow in, and rules raise care-gap alerts for abnormal values or missed milestones. Alerts become coordinator tasks, appointments and notifications. A dashboard, a per-case timeline and an audit trail show who did what and when.

All data is synthetic. CareBridge is not an EHR, a medical device or a certified clinical system.

### 2.2 Who is it for?

- **Product users (fictional, synthetic):** care coordinators who work 40–60 active cases, clinicians who review escalations, operations managers who watch SLAs and readmission risk, and platform administrators who manage rules and templates.
- **Real audience of the repository:** engineering managers, hiring managers, architects and potential clients who want to see how the author designs, builds, tests, secures and documents a non-trivial distributed system, and how the author leads a rewrite.

### 2.3 What problem does it solve?

The weeks after discharge are when follow-up breaks down: missed appointments, unnoticed bad readings, outreach that never happens. Coordination teams often track this across spreadsheets, inboxes and the EHR. CareBridge puts the whole post-discharge window into one event-driven workflow, so risk surfaces as an actionable task with an owner and a deadline, and every step is traceable.

For the repository's real audience, it solves a different problem: most portfolio projects are either a CRUD demo or a slide deck of buzzwords. CareBridge is a bounded, believable domain that is deep enough to show real architecture trade-offs, and small enough that every claim can be checked in the code.

### 2.4 Why is it technically interesting?

- **Event-driven workflow across bounded contexts.** One discharge fans out into care plans, monitoring rules, alerts, tasks and notifications through integration events, with database-per-service ownership and a CQRS read side for the dashboard and timeline.
- **Healthcare-shaped non-functional requirements.** Audit of every significant action, PHI minimization in event contracts (a v2 rule), role-based access per persona (v2), and a hard synthetic-data boundary (ADR-010).
- **Reliability is a first-class topic.** v0.6 has health checks, resilience handlers and correlation IDs. The v2 rewrite fixes the known gaps on purpose: transactional outbox/inbox instead of best-effort publish, dead-letter queues instead of infinite requeue, persistent audit instead of in-memory storage.
- **A real migration, not a greenfield.** v2 is an incremental strangler-fig rewrite of a working system from .NET 9 to .NET 11 and Aspire, from 10 deployables to 7, one bounded context at a time, with the legacy code deleted as each context cuts over.
- **Modern stack with explicit trade-offs.** Each major choice (runtime version, messaging library, hosting, identity, test strategy) is recorded in an ADR, including what was rejected and why (for example, MassTransit and MediatR because of license changes, AKS because of cost and scope).

### 2.5 What makes it different from a normal pet project?

- **It is honest about its state.** The rewrite started with a written assessment of the v0.6 codebase that lists 23 findings against it, including missing authentication, lost events and a docs-vs-reality gap. The README and repo card are being corrected to match the code.
- **It is run like a product team's codebase.** PRD, personas, workflows and NFRs come first. Work is tracked as GitHub issues with acceptance criteria, sizes, priorities and milestones. Decisions are ADRs. v2 adds a protected trunk, required CI checks, Conventional Commits and release notes per milestone.
- **Testing and security are planned per layer, not bolted on.** The v2 test strategy names every test type, its tool and the gate it blocks (PR, on demand, pre-release). Security gates (CodeQL, dependency review, gitleaks, Trivy, SBOM) are part of the CI design.
- **It will be deployed and demoable.** The v2 target is a live Azure demo with persona logins and synthetic data, not only a `docker-compose up` (planned for `v2.0.0`).
- **Before/after evidence.** The v0.6 → v2 journey is documented as a case study, so reviewers can see judgment over time, not just a final snapshot.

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

**Use now:**

> Built as a production-style open-source project: a documented product scope (PRD, personas, NFRs), ADR-driven architecture, event-driven .NET microservices with OpenTelemetry and automated tests, and an in-progress v2 rewrite that adds CI security gates, OIDC authentication, a transactional outbox and Azure Container Apps deployment.

**Use after `v2.0.0` ships** (only keep items that are actually delivered):

> Built as a production-style open-source project: ADR-driven architecture, event-driven .NET 11 microservices with a transactional outbox, OIDC-secured BFF, end-to-end OpenTelemetry, a layered test suite (unit to Playwright E2E), CI security gates and keyless deployment to Azure Container Apps.

---

## 5. GitHub topics

Proposed in #107 (20 of GitHub's 20-topic limit): the M0 set below without `azure`, plus the v2 building blocks that now
exist in the code.

```
dotnet  csharp  aspnet-core  aspire  microservices  event-driven  ddd  cqrs
wolverine  postgresql  azure-service-bus  azure-container-apps  bicep
react  typescript  opentelemetry  healthcare  care-coordination  synthetic-data  portfolio
```

The M0 set (16 topics), with its reasons as they were then:

```
dotnet  csharp  aspnet-core  microservices  event-driven  cqrs  ddd
react  typescript  opentelemetry  healthcare  care-coordination
synthetic-data  aspire  azure  portfolio
```

| Topic | Status today | Reason |
|---|---|---|
| `dotnet`, `csharp`, `aspnet-core` | Exists | Core backend stack |
| `microservices`, `event-driven` | Exists | 9 services + gateway communicating through RabbitMQ events |
| `cqrs` | Exists (in-memory read side) | Reporting read models for dashboard and timeline; made persistent in v2 |
| `ddd` | Partial | Bounded contexts and database per service exist; rich aggregates are a v2 goal |
| `react`, `typescript` | Exists | SPA |
| `opentelemetry` | Exists | Tracing/metrics wired in shared infrastructure; full pipeline in v2 |
| `healthcare`, `care-coordination` | Exists | Domain |
| `synthetic-data` | Exists | Hard rule (ADR-010) and a differentiator for a healthcare repo |
| `aspire`, `azure` | In progress | The active rewrite target. The description says "in progress", so the topic is not an overclaim. Remove if the rewrite stalls. |
| `portfolio` | Exists | Honest framing for the audience |

**Deliberately left out for now:**

| Topic | Why not yet | Add when |
|---|---|---|
| `fhir` | Only FHIR-aligned concepts in docs; the FHIR R4 facade is stretch scope (M9) and may be cut | The FHIR R4 intake/export lands |
| `kubernetes`, `aks` | Not built; descoped from the core plan | Kubernetes on kind lands (M9) |
| `rabbitmq` | Being replaced by Azure Service Bus in v2 | Not planned |
| `azure-service-bus`, `postgresql`, `keycloak`, `wolverine` | Not in the code yet | Their M1/M2 issues are merged, if there is room under the 20-topic limit |

---

## 6. Reusable blurbs

These avoid personal details on purpose; add the author's name and link where the channel needs it.

**LinkedIn headline line:**

> Building CareBridge: an open-source, event-driven .NET care coordination platform (v2 rewrite to .NET 11, Aspire and Azure in progress)

**CV bullet (short):**

> Designed and built CareBridge, an open-source post-discharge care coordination platform: 9 event-driven .NET microservices, React/TypeScript SPA, OpenTelemetry, 12 ADRs and 140 automated tests, on synthetic data.

**CV bullet (leadership variant):**

> Leading the incremental strangler-fig rewrite of a 10-service .NET 9 system to .NET 11, Aspire and Azure Container Apps: wrote the technical assessment (23 findings across security, reliability and docs accuracy), planned 10 milestones and 96 scoped issues, and set ADR-backed technology decisions and a layered test and security-gate strategy.

**Recruiter message sentence:**

> For a concrete example of how I work, CareBridge is an open-source post-discharge care coordination platform I designed and built with event-driven .NET microservices and React; I am currently leading its rewrite to .NET 11, Aspire and Azure, tracked openly with ADRs and GitHub issues.

When v2 ships, replace "in progress" / "currently leading its rewrite" with the delivered facts and add the demo URL.

---

## 7. Social preview image

- Source: [`docs/images/social-preview.svg`](images/social-preview.svg)
- Upload: [`docs/images/social-preview.png`](images/social-preview.png) (1280 × 640, GitHub's recommended size)

The image shows the project name, the tagline "Post-discharge care coordination, the first 30 days after hospital discharge", current stack keywords ("Event-driven .NET 11", "React + TypeScript", "OpenTelemetry", "Synthetic data only"), and the line "v2 · .NET 11 · Aspire · Azure Container Apps templates" (#107; until then "v2 rewrite in progress"). The PNG is the SVG rendered at 1280 × 640 in Chromium (for example with Playwright: load the SVG in a 1280 × 640 page and screenshot the `svg` element); render it again after every change to the SVG.

The PNG is uploaded manually in **Settings → General → Social preview**; GitHub has no API for it.
