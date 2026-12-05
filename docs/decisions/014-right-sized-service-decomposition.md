# ADR-014: Right-Size the Service Decomposition

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Related:** Supersedes [ADR-001](001-microservices-architecture.md); [ADR-013](013-strangler-fig-rewrite.md), [Rewrite plan §3.1](../v2/rewrite-plan.md), [#26](https://github.com/artemsemdev/CareBridge/issues/26)

## Context

ADR-001 split CareBridge into 9 services plus a gateway: 10 deployables. The decision promised that services would coordinate only through events. The v0.6 code does not keep that promise (rewrite plan finding F9):

- **Care Plan calls Care-Gap over HTTP inside an event handler.** `TaskCompletedHandler` (`src/services/careplan-service/CareBridge.CarePlanService/Handlers/TaskCompletedHandler.cs`) handles `TaskCompleted` by calling `GET /api/v1/alerts/{id}` on the Care-Gap Engine. It then reinterprets the alert's `SourceEventId` as a milestone id. If Care-Gap is down, the handler logs a warning and returns, so the milestone is never completed and nothing retries.
- **Care-Gap polls Care Plan over HTTP.** `MilestoneScanBackgroundService` (`src/services/caregap-engine/CareBridge.CareGapEngine/Services/MilestoneScanBackgroundService.cs`) fetches `GET /api/v1/care-plans?status=Active` every 15 minutes and parses another service's response DTOs to find overdue milestones.
- **Some boundaries cut through one lifecycle.** Creating a case triggers care plan activation through a `CaseCreated` event hop (`CaseCreatedHandler`), so two services must be up for one business step. Observation ingestion and care-gap rule evaluation always run as a pair: every `ObservationReceived` goes straight to `ObservationReceivedHandler`, and Care-Gap stores only rule configuration and alerts ([service catalog](../archive/v0.6/architecture/service-catalog.md) §§4–5).

The two services are coupled in both directions and in time, and they share knowledge of each other's internal models. These are the traits of a distributed monolith: it has the operational cost of microservices but not their independence.

The operational cost is real for a single part-time maintainer. Each deployable needs its own project, configuration, database (7 SQL Server databases in v0.6), health checks, resilience policies and terminal. Local development runs 10 `dotnet run` processes ([local-development.md](../developer/local-development.md), F20). In v2 the cost per deployable goes up: each one also needs a container image, an Azure Container Apps app, a managed identity, an OpenAPI document, contract snapshots, dashboards and a CI matrix entry. The [domain overview](../product/domain-overview.md) describes one narrow workflow (the first 30 days after discharge) that runs at portfolio scale. Ten deployables are more than this workflow needs.

## Decision

Consolidate the 10 v0.6 deployables into **6 bounded-context services and a BFF**. Each context is one deployable with its own database.

| Context | Responsibilities | Owned data | Publishes | Consumes | Replaces |
|---|---|---|---|---|---|
| **care-management** | Case lifecycle, care plan activation from templates, milestone tracking | Cases, assignments, status history, care plans, milestones, templates | `CaseCreated`, `CaseUpdated`, `CarePlanActivated`, `MilestoneCompleted` | `TaskCompleted`, `AppointmentCompleted` | Case Service, Care Plan Service |
| **monitoring** | Observation intake and validation, threshold and trend rules, missed-milestone detection, alert lifecycle | Observations, rule configuration, alerts, projection of active milestones | `ObservationReceived`, `AlertRaised`, `AlertAcknowledged`, `AlertResolved` | `CaseCreated`, `CaseUpdated`, `CarePlanActivated`, `MilestoneCompleted` | Observation Service, Care-Gap Engine |
| **coordination** | Coordinator work items: tasks (manual and alert-driven), follow-up appointments, SLAs | Tasks, comments, appointments, projection of open cases | `TaskCreated`, `TaskCompleted`, `AppointmentBooked`, `AppointmentCompleted`, `AppointmentMissed` | `CaseCreated`, `CaseUpdated`, `AlertRaised` | Task Service, Appointment Service |
| **notifications** | Notification rules, templating, delivery and retry, in-app inbox, real-time push | Notification rules, delivery log, inbox items | `NotificationSent` | `AlertRaised`, `AppointmentBooked`, `AppointmentMissed`, `MilestoneCompleted` | Notification Service |
| **audit** | Tamper-evident, append-only audit trail and access audit | Audit records | — | All integration events | Audit Service |
| **insights** | Dashboard and case timeline read models (CQRS read side), rebuildable by replaying events | Projections only | — | All integration events | Reporting Service |
| **bff** | OIDC session, YARP routing, SPA hosting, SignalR hub | None (session state only) | — | — | Gateway |

The event names are the v0.6 vocabulary. Each context milestone finalizes its own event contracts. `CaseCreated` will stop carrying the patient name and diagnosis (F10).

The legacy couplings disappear as follows:

- **Plan activation** becomes a local transaction inside care-management.
- **Ingestion → evaluation** runs in-process inside monitoring.
- **The milestone scan** reads monitoring's local projection, which is built from `CarePlanActivated` and `MilestoneCompleted`.
- **The HTTP lookup in `TaskCompletedHandler` is gone.** `AlertRaised` carries the milestone id for missed-milestone alerts. Coordination copies it onto the task and returns it in `TaskCompleted`.

**Draft context map.** This is a working sketch. The final diagram will be produced with Archify in the launch milestone (rewrite plan §7).

```mermaid
flowchart LR
    spa["SPA (browser)"] -->|"HTTPS, cookie session"| bff["bff<br/>OIDC · YARP · SignalR"]

    subgraph domain["Domain contexts"]
        cm["care-management<br/>Case + Care Plan"]
        mon["monitoring<br/>Observation + Care-Gap"]
        coord["coordination<br/>Task + Appointment"]
        notif["notifications"]
    end

    audit["audit"]
    ins["insights"]

    bff -.->|"sync HTTP (only synchronous path)"| domain
    bff -.-> audit
    bff -.-> ins

    cm -->|"CaseCreated, CaseUpdated,<br/>CarePlanActivated, MilestoneCompleted"| mon
    cm -->|"CaseCreated, CaseUpdated"| coord
    mon -->|"AlertRaised"| coord
    coord -->|"TaskCompleted, AppointmentCompleted"| cm
    mon -->|"AlertRaised"| notif
    coord -->|"AppointmentBooked, AppointmentMissed"| notif
    cm -->|"MilestoneCompleted"| notif
    domain ==>|"all integration events"| audit
    domain ==>|"all integration events"| ins
```

Solid arrows are point-to-point integration events, thick arrows mean "subscribes to every integration event", and dotted arrows are the BFF's synchronous HTTP calls.

### Communication rules

1. **Contexts communicate only through asynchronous integration events.** Events are published through a transactional outbox and received through an inbox, as decided in ADR-016. No context calls another context synchronously, whether over HTTP or gRPC, in a request path, an event handler or a background job.
2. **Contexts use local projections, not remote queries.** A context that needs another context's data keeps a local projection of it, fed by events (event-carried state transfer). Events carry the minimum operational state that consumers need: identifiers, statuses and due dates, not patient demographics or clinical narrative.
3. **BFF → service is the only synchronous path.** The BFF may subscribe to events only to push them to browsers over SignalR. It owns no business data.
4. **No shared databases.** Each context owns one database and one schema. No context reads or writes another context's tables or joins across them.
5. **Integration-event contracts are the only shared types.** They are versioned and snapshot-tested.

### Module internals

Each context consists of two production projects:

- **`<Context>.Domain`** is pure: aggregates, state machines, value objects and domain rules. It references no ASP.NET Core, EF Core, messaging or other infrastructure packages.
- **`<Context>.Api`** is the host. It contains vertical-slice features (endpoint, validation, handler) and the infrastructure (EF Core `DbContext`, migrations, outbox, event handlers, projections).

ArchUnitNET tests enforce the boundaries on every PR:

- `Domain` does not depend on `Api` or on infrastructure namespaces.
- No context references another context's `Domain` or `Api`.
- Cross-context types come only from integration-event contracts.

## Consequences

**Positive:**

- The two synchronous couplings found in v0.6 (F9) are removed by design. A context can be down without stalling another context's event handlers.
- Steps that belong to one business transaction, such as case creation plus plan activation, or observation plus rule evaluation, become local and atomic instead of eventually consistent.
- Fewer moving parts: 7 deployables instead of 10, 6 databases instead of 7 SQL databases plus 2 in-memory stores, two fewer internal event hops (`CaseCreated` → Care Plan, `ObservationReceived` → Care-Gap), and no service-to-service HTTP. Local orchestration, CI and Azure Container Apps costs drop accordingly.
- The design still demonstrates the distributed-system patterns that matter for the portfolio: outbox and inbox, event choreography, projections, trace propagation, and a BFF with zero trust toward services.
- The `Domain`/`Api` split and the architecture tests keep each context internally modular, so a later merge or split stays cheap (see the triggers below).

**Negative:**

- **Ingestion and rule evaluation can no longer scale independently.** Monitoring scales as one unit, so a burst of observations also scales the rules engine, and a rule-evaluation bug can affect ingestion in the same process. Mitigation: ingestion acknowledges after persisting and hands off to evaluation on an in-process durable queue, so the 200 ms acknowledgment budget ([NFRs](../archive/v0.6/product/non-functional-requirements.md)) does not depend on rule cost.
- Case and Care Plan, and Task and Appointment, can no longer be deployed or rolled back separately. Each merged context has a larger blast radius.
- Local projections duplicate data and are eventually consistent. Each projection needs a rebuild path and idempotent handlers.
- Event-carried state transfer is in tension with PHI minimization. Every event field has to be justified, and contract reviews enforce this.
- This ADR supersedes ADR-001, which publicly argued for 10 services. The case study has to explain the change honestly.

## Alternatives Considered

**Keep the 9 services plus gateway:** This would leave the v0.6 boundaries untouched and would only require rewriting each service in place. It was rejected for two reasons. The bidirectional coupling between Care Plan and Care-Gap is caused by the boundaries themselves, so fixing it within those boundaries would need extra events and projections between services that always change together. And the per-deployable overhead (images, apps, identities, databases, pipelines) would be about 40% higher than with the chosen option, with no benefit at this scale.

**Modular monolith (single deployable, one module per context):** This is the simplest option to run. It provides in-process messaging, a single database server, and one image and one app to operate. It is a legitimate production pattern, and the module structure above is deliberately compatible with it. It was not chosen because a single process would not exercise the patterns that are central to the CareBridge technical narrative: a broker with an outbox, independent deployment and scaling per context, service-to-service zero trust, and distributed tracing across processes.

**We would move to a modular monolith if any of these holds:**

- Over a full milestone, most PRs (more than 50%) change two or more contexts together. That would mean the boundaries are wrong rather than the deployment model.
- A feature needs a cross-context transaction or a synchronous cross-context query that a projection cannot serve.
- The idle cost of 7 Azure Container Apps apps exceeds the demo budget, or cold starts break the demo's latency budgets, even with scale-to-zero.
- Per-deployable plumbing (images, identities, pipelines, broker topology) consumes more than about 20% of the effort of a context milestone.

**We would split a context further if any of these holds:**

- Load tests (k6) show observation ingestion missing its 200 ms p95 acknowledgment, or alert freshness missing its 30 s p95, because rule evaluation competes for resources, and scaling the whole monitoring app is not cost-effective.
- A part of a context gains a distinct security or compliance boundary, for example an external scheduling integration with its own credentials.
- A second team takes ownership of part of a context, or two parts need different release cadences.
