# Coordination

The coordination bounded context ([ADR-014](../../../docs/decisions/014-right-sized-service-decomposition.md)): the
coordinators' tasks ([#77](https://github.com/artemsemdev/CareBridge/issues/77)) and the patients' appointments
([#78](https://github.com/artemsemdev/CareBridge/issues/78)) (M5). It will replace the v0.6 Task Service and Appointment
Service at the coordination cutover.

The context was built **contracts-first**. Care-management consumes `task-completed` and `appointment-completed` since
[#65](https://github.com/artemsemdev/CareBridge/issues/65), before coordination itself existed. The producer owns an
event's contract ([event contract policy](../../../docs/architecture/event-contract-policy.md)), so the two events lived
in coordination's own Contracts project from the start. #77 added the Domain, Api and Migrator projects and publishes
`TaskCompleted` exactly as committed.

| Project | What it holds | Status |
|---------|---------------|--------|
| `Coordination.Domain` | The `CareTask` aggregate, its state machine, the SLA policy and the alert-to-task policy. No infrastructure. | Tasks done (#77); appointments #78 |
| `Coordination.Api` | The host: the task API, the consumer of monitoring's `alert-raised`, `CoordinationDbContext` and its migrations, messaging and telemetry. | Tasks done (#77); appointments #78 |
| `Coordination.Contracts` | `TaskCreated`, `TaskAssigned`, `TaskStatusChanged`, `TaskCompleted` and `AppointmentCompleted` (see [Integration events](#integration-events)). The only project other contexts may reference. | Done (#65, #77) |
| `Coordination.Migrator` | Applies the migrations and creates Wolverine's message store. Seeds nothing: tasks come from alerts and coordinators. Runs before the API. | Done (#77) |

Tests: `tests/Coordination.Domain.Tests` (unit, CsCheck property-based and acceptance-case tests, ADR-019 layers 1 and
2), `tests/Coordination.Api.Tests` (the API through `WebApplicationFactory` on PostgreSQL, the alert consumer, the
authorization matrix and the OpenAPI contract, layers 3 and 6) and `tests/Coordination.Integration.Tests` (the migrator,
the consumer and the events against PostgreSQL and the Service Bus emulator, layers 4 and 5).

## Domain model

```text
Coordination.Domain/
├── Common/      AggregateRoot, IDomainEvent, DomainError, Result<T> (a union), Transition
└── CareTasks/   CareTask, CareTaskStatus, CareTaskAction, TaskType (TaskTypeCodes), TaskPriority, TaskSlaPolicy,
                 SourceAlert (AlertKind, AlertSeverity), AlertTaskPolicy, Assignment, the domain events
```

Factories and commands return `Result<T>` or a `DomainError`:

| Error | Meaning | HTTP |
|---|---|---|
| `ValidationFailed(field, problem)` | A value breaks a rule (title, description, due date, assignee) | `400`, a field error |
| `InvalidTransition(from, action)` | The status does not allow the action | `409` |
| `NotPermitted(rule, …)` | A rule about this task forbids the caller what the permission allows | `403` with `rule` |
| `RuleViolated(rule, …)` | Another business rule | `409` with `rule` |

### Lifecycle

```text
          start            complete
  Open ─────────▶ InProgress ─────────▶ Completed
   │ ▲               │  │
   │ └── reopen ─────┘  │ defer
   │ defer              ▼
   └──────────────▶ Deferred ── reopen ──▶ Open
  cancel: from Open, InProgress or Deferred ──▶ Canceled
```

- An open task cannot be completed directly: someone starts it first, so the queue shows who works on it.
- A deferred task is reopened before it is started again. Completed and canceled tasks are closed; nothing changes them.
- Every transition sets its timestamp (`startedAt`, `deferredAt`, `completedAt` and `completedBy`, `canceledAt` and
  `canceledBy`). The status check comes first, so a closed task always answers `409`, whoever calls.
- **Assignment rules** (they only narrow the permissions, ADR-018): `:start` assigns the caller when the task is
  unassigned, and is refused (`403`, rule `task.assigned-to-another`) when it is assigned to someone else; `:complete`
  is for the assignee only (`403`, rule `task.only-assignee-completes`). A coordinator who must take over a task asks
  someone with `coordination.assign` to reassign it.

### SLA due dates

`TaskSlaPolicy` gives each priority a time to act, configured under `Coordination:Tasks` (`appsettings.json`), checked
at start (monotonic: Urgent ≤ High ≤ Medium ≤ Low, Low at most 30 days):

| Priority | Default SLA | Setting |
|---|---|---|
| Urgent | 1 hour | `UrgentSla` |
| High | 4 hours | `HighSla` |
| Medium | 24 hours | `MediumSla` |
| Low | 72 hours | `LowSla` |

An alert's task is due its SLA after the alert was **raised** (not after the event arrived), so a delayed delivery does
not extend the deadline. A manual task is due at the `dueAt` the coordinator gives (after now, at most 365 days ahead)
or its SLA from now. A task is **overdue** when it is open, in progress or deferred and past its due date; it is
computed on read, never stored. `DueSoonWindow` (4 hours) is the "due soon" counter of `tasks:summarize`.

### Alerts to tasks

`AlertTaskPolicy` turns monitoring's `alert-raised` into one follow-up task:

| Alert | Task type (`taskTypeCode`) | Priority | Title |
|---|---|---|---|
| `Threshold`, `Trend` | `alertFollowUp` (`alert-follow-up`) | Critical → Urgent, High → High, Medium → Medium, Low → Low | `Review <Severity> <type> alert: <ruleCode>` |
| `MissedMilestone` | `missedMilestoneFollowUp` (`missed-milestone-follow-up`); carries the `milestoneId` | as above | `Follow up on missed milestone` |

Every severity creates a task by default; `Coordination:Tasks:MinimumAlertSeverity` raises the bar. A missed-milestone
alert without a `milestoneId`, an empty alert or case id, or an unknown type or severity breaks monitoring's contract
and is refused as non-transient (dead-lettered at once). `alert-resolved` is not consumed: a resolved alert's task stays
for the coordinator to complete or cancel (an open decision for the coordination cutover).

**Exactly one task per alert.** The inbox drops a redelivered message id. A copy with a new id finds the alert's task
(`AlertTaskDecision.AlreadyCreated`) and changes nothing. Two copies handled at once race to insert; the unique index
`ux_care_tasks_alert_id` lets one win, and the loser's unique violation is retried (`AlertRaisedHandler.Configure`)
and finds the winner's task. Nothing is dead-lettered for a lost race.

## API

Through the BFF at `/api/coordination/v1/...`; the OpenAPI document is
[contracts/openapi/coordination.v1.json](../../../contracts/openapi/coordination.v1.json). Enums are camelCase strings.

| Method and route | Permission | Cora (coordinator) | Dr. Lee (clinician) | Omar (ops manager) | Ava (auditor) |
|---|---|---|---|---|---|
| `GET /api/v1/tasks` | `coordination.read` | yes | yes | yes | `403` |
| `GET /api/v1/tasks/{id}` | `coordination.read` | yes | yes | yes | `403` |
| `GET /api/v1/tasks:summarize` | `coordination.read` | yes | yes | yes | `403` |
| `POST /api/v1/tasks` | `coordination.write` | yes | `403` | `403` | `403` |
| `POST /api/v1/tasks/{id}:start`, `:complete`, `:defer`, `:reopen`, `:cancel` | `coordination.write` | yes | `403` | `403` | `403` |
| `POST /api/v1/tasks/{id}:assign` | `coordination.assign` | yes | `403` | yes | `403` |

- **List** (`GET /tasks`): the work queue, earliest due first, then most urgent, then id; a keyset cursor
  (`cursor`, `pageSize` 1 to 100, default 25). Filters: `assignee` (a subject, or `me`), `unassigned`, `status`,
  `type` and `priority` (each repeatable), `caseId`, `dueBefore`, `overdue`. `assignee` with `unassigned=true` is a
  `400`.
- **Get** returns the task with its `ETag` (the row version), also as `etag` in the body.
- **Create** requires `Idempotency-Key` (a retry replays the first `201`); body `caseId`, `title` (≤ 200),
  `description`? (≤ 2000), `priority`, `dueAt`?. `201` with `Location` and `ETag`.
- **Commands** (AIP-136 custom methods) require `If-Match`: `428` without it, `412` with a stale ETag (with the current
  one), `404` for an unknown task, `409` for a move the status does not allow, `403` with `rule` for an assignment rule;
  `200` with the task and its new `ETag`. `:assign` takes `{ "assigneeId": "<subject>" }` (1 to 256 characters, no
  white space); assigning the current assignee is a `200` that changes and publishes nothing. There is no user
  directory yet: the assignee is any subject.
- **Summarize** (`GET /tasks:summarize?assignee=me&caseId=…`): open, in-progress and deferred counts, and how many are
  overdue, due soon and unassigned.

## Persistence

`care_tasks` in `coordination-db` (PostgreSQL, snake_case, enums as text, the `xmin` row version as the ETag, audit
columns). `priority_rank` is a stored generated column (Low 0, Medium 1, High 2, Urgent 3) for the queue order.

| Index | Serves |
|---|---|
| `ux_care_tasks_alert_id` (unique, where `alert_id is not null`) | One task per alert |
| `ix_care_tasks_queue` (`due_at`, `priority_rank desc`, `id`) | The list order and its keyset cursor |
| `ix_care_tasks_assignee_id_status` | `assignee=me` |
| `ix_care_tasks_case_id` | A case's tasks |
| `ix_care_tasks_status_due_at` | `overdue`, `tasks:summarize` |

## Integration events

Published through the outbox after the task is saved; none carries a title, a description or another free text (PHI
guard in `tests/Contracts.Tests`). Users are `<role>UserId` GUIDs: `SubjectUserIds.FromSubject` (BuildingBlocks.Security)
maps a token subject to a stable UUID, the same in every context.

| Event | Payload | Published when | Consumed by |
|---|---|---|---|
| `carebridge.coordination.task-created` v1 | `taskId`, `caseId`, `taskTypeCode`, `priority`, `dueAt`, `createdAt`, `alertId`?, `milestoneId`? | A task is created (alert or coordinator) | audit; notifications (M6) |
| `carebridge.coordination.task-assigned` v1 | `taskId`, `caseId`, `assigneeUserId`, `priority`, `dueAt`, `assignedAt`, `previousAssigneeUserId`? | `:assign` changes the assignee, or `:start` assigns the caller | audit; notifications (M6) |
| `carebridge.coordination.task-status-changed` v1 | `taskId`, `caseId`, `status`, `previousStatus`, `changedAt` | Every transition | audit |
| `carebridge.coordination.task-completed` v1 | `taskId`, `caseId`, `completedByUserId`, `completedAt`, `alertId`?, `milestoneId`? | `:complete` (after its `task-status-changed`) | care-management: completes the milestone; audit |
| `carebridge.coordination.appointment-completed` v1 | `appointmentId`, `caseId`, `appointmentType`, `completedAt`, `milestoneId`? | #78 | care-management |

The context consumes monitoring's `carebridge.monitoring.alert-raised` v1 on its subscription `coordination`. The
schemas are in [contracts/events](../../../contracts/events/README.md).

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `Coordination:Tasks:UrgentSla` … `LowSla` | `01:00:00`, `04:00:00`, `1.00:00:00`, `3.00:00:00` | The SLA per priority |
| `Coordination:Tasks:MinimumAlertSeverity` | `Low` | Alerts below it create no task |
| `Coordination:Tasks:DueSoonWindow` | `04:00:00` | The "due soon" window of `tasks:summarize` (1 minute to 7 days) |

## Wire it into the AppHost

Done in `src/AppHost/CareBridge.AppHost/AppHost.cs` (#77): `AddCareBridgeContext("coordination", …)` creates
`coordination-db`, runs `coordination-migrator` to completion, then starts `coordination` with
`.WithCareBridgeMessaging(messaging)` and `.WithCareBridgeIdentity(identity)` (audience `carebridge-coordination`; in
Azure the parameter `coordination-api-client-id`, `CAREBRIDGE_COORDINATION_API_CLIENT_ID`), and
`bff.WithContextRoute(coordination.Api)` routes `/api/coordination/...`. The topics are declared with
`messaging.AddCareBridgeIntegrationEvent<T>(subscribers)`, and `alert-raised` has the `coordination` subscription.
