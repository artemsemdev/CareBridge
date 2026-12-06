# 03 · Components

**Document type:** Architecture: C4 level 3
**Status:** Living document, checked against the code of v2.0.0
**Last updated:** 2026-12-05

What is inside each container of [02 · Containers](02-containers.md): the shape all six contexts share (vertical slices,
a pure domain, the transactional outbox and the durable inbox), then what is particular to each context, the BFF and the
SPA. Each context's README is the detailed reference; this page is the map.

---

## The shape every context shares

### Projects and dependency rules

```text
src/Contexts/<Context>/
├── <Context>.Domain/      Aggregates, state machines, rules and policies. No infrastructure, no clock.
├── <Context>.Api/         The host: Features/<Feature>/ slices, Infrastructure/ (DbContext, migrations, telemetry).
├── <Context>.Contracts/   The integration events it publishes. The only project another context may reference.
└── <Context>.Migrator/    Migrations, Wolverine's message store, seed data; runs before the Api.
```

![Solution layout: the top-level folders of the repository and the projects of src/; every context has the same four projects](../images/repository/solution.png)

*Solution layout: [interactive diagram](../diagrams/repository/solution.tree.html) · [dark theme](../images/repository/solution-dark.png)*

`tests/Architecture.Tests` enforces the rules on every build
([solution structure §5](../developer/solution-structure.md#5-architecture-tests)): a Domain project uses no ASP.NET
Core, EF Core, Wolverine or Azure type; no context uses another context's Domain or Api; **no context makes an outbound
HTTP or gRPC call** (`Context_MakesNoSynchronousCalls`); Contracts projects hold events only; the BFF references no
context. New contexts are scaffolded from [`templates/carebridge-context`](../../templates/carebridge-context/README.md),
which CI builds and tests in a throwaway copy of the repository.

### Vertical slices

Each feature of an Api is a folder, `Features/<Feature>/`, with its endpoint and its handler, or a message handler for
an event the context consumes, or a background job. `Features/FeatureRegistration.cs` is the one place that registers
the slices and maps them into endpoint groups under `/api/v1`, each endpoint with the one permission it requires
(`RequirePermission(Permissions.X.Y)`). `Features/Shared/` holds what several slices share: the response types, the
command runner that loads an aggregate, checks `If-Match`, runs the domain command and saves, the mapping of domain
errors to problem details (`DomainProblems.cs`), the domain-to-integration event mapper (`IntegrationEventMapper.cs`) and
the OpenAPI examples. The API conventions are in the [developer guide](../developer/api-conventions.md).

### Domain

Aggregates change only through their own methods and return a `Result`: the new state, or a `DomainError` that the API
maps to `400`, `404`, `409` (`InvalidTransition`, `RuleViolated`) or `412`. Each state machine is a table in code
(`TargetStatus(from, action)`). Every command takes the current instant as an argument (`now`), so the domain has no
clock and the tests move time freely. Aggregates record domain events, which the Api maps to integration events before
the commit.

### Persistence

One `DbContext` per context (`Infrastructure/Persistence`), on the context's own PostgreSQL database, with the
conventions of `CareBridge.BuildingBlocks.Data`: snake_case names, enums as text, UTC instants, audit columns
(`created_at`, `created_by`, `updated_at`, `updated_by`) and PostgreSQL's `xmin` as every row's concurrency token, which
is also the resource's `ETag` ([data access](../developer/data-access.md)).

### Outbox, inbox and local queues

`AddCareBridgeMessaging<TDbContext>()` (`CareBridge.BuildingBlocks.Messaging`) wires Wolverine to Service Bus and to the
context's database ([messaging guide](../developer/messaging.md)):

```text
command slice:   load aggregate ─▶ domain command ─▶ IntegrationEventMapper ─▶ IIntegrationEventPublisher.PublishAsync
                 ─▶ IUnitOfWork.CommitAsync: the aggregate's rows and the outbox rows in ONE transaction
                 ─▶ after the commit, Wolverine sends the envelopes to the topics (or later, if the broker is down)

event handler:   Service Bus subscription ─▶ durable inbox (message id; a redelivery is dropped)
                 ─▶ handler with the DbContext: inbox row + changes + cascaded events in ONE transaction
                 ─▶ failure: retried in process (200 ms, 1 s), then wolverine_dead_letters; a malformed message at once
```

An event is published if and only if its change is stored, and a consumer applies each message at most once even
though delivery is at least once. Work a context hands to itself asynchronously goes through the same outbox to a
**durable local queue** instead of the broker: monitoring's `rule-evaluation` and `alert-escalation`, coordination's
`appointment-missed-check` and notifications' `email-delivery`. Scheduled messages (an escalation 15 minutes after a
critical alert, a missed-appointment check after the grace period) are durable the same way. Each context runs a
dead-letter monitor that publishes the gauge `carebridge.messaging.dead_letters` and a `Degraded` health check while
any dead letter exists.

### Telemetry

Each Api has a `CareBridge.<Context>` meter and activity source (`Infrastructure/Telemetry/<Context>Telemetry.cs`) with
counters for its domain facts, recorded after the commit; cases, users and readings are never tags. ServiceDefaults adds
the HTTP, EF Core, Npgsql and Wolverine instrumentation ([developer guide](../developer/observability.md)).

---

## care-management

[README](../../src/Contexts/CareManagement/README.md) · ERD:

![Care-management data model: cases, care_plans and milestones](../images/domain/care-management.png)

*[Interactive diagram](../diagrams/domain/care-management.erd.html) · [dark theme](../images/domain/care-management-dark.png)*

| Component | Where | What it does |
|---|---|---|
| `Case`, `CarePlan` (with `Milestone`) aggregates | `CareManagement.Domain/Cases`, `/CarePlans` | The case lifecycle and the plan's milestones; `CaseLifecyclePolicy` spans the two (activation at intake; closing or readmitting a case cancels its plan) |
| Care-plan templates | `CareManagement.Domain/Templates/*.json` (embedded, schema-validated at start) | `heart-failure`, `copd`, `post-surgical` and `general`, chosen by the longest ICD-10 prefix of the primary diagnosis |
| Intake | `Features/OpenCase` | Opens the case, instantiates and activates its plan, publishes `case-opened`, `case-status-changed` and `care-plan-activated`, all in one transaction |
| Case and plan commands and queries | `Features/TransitionCase`, `CompleteMilestone`, `SkipMilestone`, `GetCase`, `ListCases`, `GetCarePlan` | Through `MilestoneCommandRunner` for the milestone commands |
| Milestone scheduler | `Features/AdvanceMilestones` | A hosted service on a timer (every 15 minutes by default): Pending → Due on the due date, Due → Missed after the grace period (2 days), each plan saved only over the version it read, so every replica can run it without a lock; publishes `milestone-missed` |
| Coordination consumers | `Features/CompleteMilestoneFromCoordination` | `task-completed` and `appointment-completed` with a `milestoneId` complete the milestone (a missed one too) and publish `milestone-completed` |

![Case lifecycle](../images/domain/case.png)

*Case lifecycle: [interactive diagram](../diagrams/domain/case.lifecycle.html) · [dark theme](../images/domain/case-dark.png)*

![Care plan lifecycle](../images/domain/care-plan.png)

*Care plan and milestone lifecycle: [interactive diagram](../diagrams/domain/care-plan.lifecycle.html) · [dark theme](../images/domain/care-plan-dark.png)*

---

## monitoring

[README](../../src/Contexts/Monitoring/README.md) · ERD:

![Monitoring data model: observations and alerts](../images/domain/monitoring.png)

*[Interactive diagram](../diagrams/domain/monitoring.erd.html) · [dark theme](../images/domain/monitoring-dark.png)*

| Component | Where | What it does |
|---|---|---|
| `Observation` aggregate and the observation catalog | `Monitoring.Domain/Observations` | Seven LOINC-coded types, each with its unit and plausible range |
| Rules engine | `Monitoring.Domain/Rules` (definitions embedded as versioned JSON) | Threshold rules per type and the weight-gain trend rule; each hit carries the rule id and version |
| Ingestion | `Features/RecordObservation`, `RecordObservationBatch`, `Features/Shared/ObservationIngestion.cs` | Stores the readings (a batch of up to 500 all or nothing), publishes `observation-recorded` and stages `EvaluateObservationRules` on the local queue `rule-evaluation` in the same transaction; the request does not wait for the rules |
| Rule evaluation | `Features/EvaluateRules` | Runs the rules over the stored readings (and a case's weights within 7 days) and hands the hits to the port `IRuleHitHandler` |
| `Alert` aggregate and de-duplication | `Monitoring.Domain/Alerts`, `Features/RaiseAlerts` | Collapses the hits of one rule for one case into one current alert (unique index per case and rule); raises a new one when the hit is more severe or the window passed; publishes `alert-raised` |
| Escalation | `Features/EscalateAlerts` | A Critical alert schedules `EscalateAlert` on `alert-escalation` at raised time + SLA (15 minutes); if it is still Open, publishes `alert-escalated` |
| Missed milestones | `Features/RaiseMissedMilestoneAlerts` | Consumes `milestone-missed` and raises one `MissedMilestone` alert per milestone (unique index) |
| Triage | `Features/AcknowledgeAlert`, `ResolveAlert`, `BatchAcknowledgeAlerts`, `ListAlerts`, `GetAlert`, `SummarizeAlerts` | Publishes `alert-acknowledged` and `alert-resolved` |

![Alert lifecycle](../images/domain/alert.png)

*Alert lifecycle: [interactive diagram](../diagrams/domain/alert.lifecycle.html) · [dark theme](../images/domain/alert-dark.png)*

---

## coordination

[README](../../src/Contexts/Coordination/README.md) · ERD:

![Coordination data model: care_tasks and appointments](../images/domain/coordination.png)

*[Interactive diagram](../diagrams/domain/coordination.erd.html) · [dark theme](../images/domain/coordination-dark.png)*

| Component | Where | What it does |
|---|---|---|
| `CareTask` aggregate, SLA and alert-to-task policies | `Coordination.Domain/CareTasks` | Task lifecycle; the due time from the priority's SLA; the task type and priority from the alert |
| Alert tasks | `Features/CreateAlertTasks` | Consumes `alert-raised` and creates exactly one task per alert at or above `Coordination:Tasks:MinimumAlertSeverity` (default Low, so every alert) with a unique index on `alert_id`, copying a missed milestone's id onto the task |
| Task commands and queries | `Features/CreateTask`, `AssignTask`, `TransitionTask` (start, complete, defer, reopen, cancel), `ListTasks`, `GetTask`, `SummarizeTasks` | Publish `task-created`, `task-assigned`, `task-status-changed` and, on completion, `task-completed` |
| `Appointment` aggregate and missed-appointment policy | `Coordination.Domain/Appointments` | Proposed → Booked → Completed, Canceled or NoShow |
| Appointment commands and queries | `Features/CreateAppointment`, `TransitionAppointment` (book, complete, cancel, mark no-show), `ListAppointments`, `GetAppointment` | Publish `appointment-booked`, `appointment-status-changed`, `appointment-completed` and `appointment-missed` |
| Missed-appointment check | `Features/DetectMissedAppointments` | Booking schedules `DetectMissedAppointment` on `appointment-missed-check` for the start + grace period (4 hours); an appointment still Booked then is reported missed, once |

![Task lifecycle](../images/domain/task.png)

*Task lifecycle: [interactive diagram](../diagrams/domain/task.lifecycle.html) · [dark theme](../images/domain/task-dark.png)*

![Appointment lifecycle](../images/domain/appointment.png)

*Appointment lifecycle: [interactive diagram](../diagrams/domain/appointment.lifecycle.html) · [dark theme](../images/domain/appointment-dark.png)*

---

## notifications

[README](../../src/Contexts/Notifications/README.md) · ERD:

![Notifications data model: notifications](../images/domain/notifications.png)

*[Interactive diagram](../diagrams/domain/notifications.erd.html) · [dark theme](../images/domain/notifications-dark.png)*

| Component | Where | What it does |
|---|---|---|
| Routing policy and rules | `Notifications.Domain/Routing`, `Notifications:Routing` in `appsettings.json` | Picks roles and channels by event kind and severity; recipients come from a configured directory of the four personas |
| Notifier | `Features/Notify` | Consumes `alert-raised`, `alert-escalated` and `appointment-missed`; creates at most one notification per event, recipient and channel (unique index); an in-app one is stored `Sent` and publishes `notification-sent` |
| Templates | `Infrastructure/Templates` | Scriban templates without PHI: the notification says that something happened to a case and links to the SPA |
| E-mail delivery | `Features/DeliverEmail`, `Infrastructure/Email` | `SendNotificationEmail` on `email-delivery`, sent through SMTP or Azure Communication Services, retried after 10 s, 1, 5 and 15 minutes, then `Failed`; publishes `notification-sent` when the provider accepts it |
| Inbox | `Features/ListNotifications`, `GetNotification`, `MarkNotificationRead`, `MarkAllNotificationsRead`, `CountUnreadNotifications` | The caller's own in-app notifications, matched by the token's `sub` |

---

## audit

[README](../../src/Contexts/Audit/README.md) · [design](audit-log.md) · ERD:

![Audit data model: audit_records](../images/domain/audit.png)

*[Interactive diagram](../diagrams/domain/audit.erd.html) · [dark theme](../images/domain/audit-dark.png)*

| Component | Where | What it does |
|---|---|---|
| Recorder | `Features/RecordEvents` (`AuditEventsHandler`, `AuditedEvents`) | Listens on the `audit` subscription of every topic (the event types of every Contracts project it references, which a test keeps equal to `contracts/events`); one record per event id |
| Appender | `Features/RecordEvents/AuditAppender.cs` | Takes a transaction-level advisory lock, so appends are serial, and links each record to the previous one with a SHA-256 hash of its canonical form (`Audit.Domain/Chain`) |
| Append-only access | `Infrastructure/Persistence/AppendOnlyAccess.cs`, `Audit.Migrator/AppendOnlyRolesMigrationStep.cs` | Locally the API connects as `carebridge_audit_api`, which may only `SELECT` and `INSERT` audit records; a health check reports `Degraded` if it could do more |
| Query, verify, export | `Features/ListAuditRecords`, `GetAuditRecord`, `VerifyAuditChain`, `ExportAuditRecords` | Filtered and paged reads; the chain verified as a stream; a case's trail as CSV |

---

## insights

[README](../../src/Contexts/Insights/README.md) · ERD:

![Insights data model: the event archive and the projection tables](../images/domain/insights.png)

*[Interactive diagram](../diagrams/domain/insights.erd.html) · [dark theme](../images/domain/insights-dark.png)*

| Component | Where | What it does |
|---|---|---|
| Consumer | `Features/ProjectEvents` (`InsightsEventsHandler`, `EventProjector`) | Listens on the `insights` subscription of every context event; in one transaction takes the projection gate shared, archives the event (`ON CONFLICT (event_id) DO NOTHING`: a duplicate stops here) and projects it |
| Projector | `Insights.Domain/Projections` | Maps each fact into per-entity states (`case_state`, `alert_state`, `task_state`, `milestone_state`, `appointment_state`) with merges that are commutative, associative and idempotent, so events may arrive in any order; adds timeline entries and the daily alert counts |
| Projection writer | `Infrastructure/Projections/ProjectionWriter.cs` | Merges the changed rows; the shared daily count is one atomic `INSERT ... ON CONFLICT ... DO UPDATE` |
| Event archive and rebuild | `Infrastructure/Projections/EventArchive.cs`, `ProjectionRebuilder.cs`, `Insights.Migrator` | Replays the archive into shadow tables and swaps them in atomically under the exclusive gate, when the projection version changes or on `--rebuild-projections`; a checksum proves the rebuild equals the live result |
| Read models | `Insights.Domain/Queries`, `Features/GetDashboard`, `GetCaseTimeline`, `GetAlertStats`, `GetTaskSla`, `GetWorkload` | Key figures, the case timeline, alerts per day, task SLA compliance and the workload per coordinator, computed at query time against an `asOf` instant |

---

## BFF

[README](../../src/Bff/CareBridge.Bff/README.md). Namespaces of `src/Bff/CareBridge.Bff`:

| Component | Folder | What it does |
|---|---|---|
| Authentication | `Authentication/` | The OIDC handler and the session cookie; refreshes the access token a minute before it expires and ends the session when the identity provider refuses |
| Demo sign-in | `Demo/` | `DemoSignInEndpoints` and `DemoLoginAgent`: the one-click persona sign-in of a local demo run (#100), mapped only when `Bff:DemoSignIn` is on; refused at start-up outside `Development` or with Entra (`Configuration/BffDemoSignInValidator.cs`) |
| Sessions | `Sessions/` | `DatabaseTicketStore`: the authentication ticket, tokens included, encrypted with Data Protection in the `bff` database under the SHA-256 of the cookie's random key; expired sessions cleaned every 10 minutes |
| Tokens | `Tokens/` | `AudienceTokenProvider`: one access token per context audience, cached per audience and session |
| Proxy | `Proxy/` | YARP routes from `ProxyRoutes`, the access-token middleware, the `Location` rewrite, and `ContextCircuitBreakerMiddleware` (Polly) with a timeout per context |
| Security | `Security/` | The `X-CSRF` check, security headers (CSP, HSTS, COEP, ...), the request-size limit and the per-user rate limit |
| Live updates | `Live/` | `LiveEventListener` (one processor per topic on subscription `bff`), `LiveEventRouter` (by permission, never by role list), `LiveHub` (no client methods) and `LiveTracing` (a consumer span per event in the publisher's trace, a span per push) |
| Access auditing | `AccessAudit/` | `PatientRecordAccessMiddleware` and `AuditedReads`: a successful case-scoped `GET` queues `patient-record-accessed`, at most once per user and case per window; `AccessEventPublisher` sends batches |
| SPA hosting | `Spa/` | The built SPA from `wwwroot`, or the Vite dev server in run mode |

## SPA

[README](../../src/Frontend/README.md). `src/Frontend/src` is organized by feature, mirroring the contexts:

| Folder | What it holds |
|---|---|
| `features/<context>/` (`care-management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights`) | Each feature's screens, its React Query hooks over the client generated from the context's OpenAPI document, and its invalidation helpers |
| `routes/` | TanStack Router file routes: cases (list and detail), alerts, tasks, appointments, inbox, insights, audit, and the `/admin` placeholder; each guarded by the permission of its navigation item |
| `app/demo/`, `shared/demo/`, `shared/tour/` | The demo experience (#100): the signed-out persona landing page, the persona switcher's sign-in calls, the per-role product tour and the synthetic-data banner |
| `app/live/` | What a push does (`live-updates.ts`): each push invalidates its feature's queries (the data always comes from the APIs), alert and task pushes also re-read the dashboard after 2 and 10 seconds, and a reconnect invalidates the alerts, notifications, tasks and insights |
| `shared/` | The SignalR connection to `/bff/hubs/live` and its state (`shared/live`), the generated API clients (`shared/api`), the current user and permissions (`shared/auth`), layout and navigation, UI components with Storybook stories, problem-details states |
