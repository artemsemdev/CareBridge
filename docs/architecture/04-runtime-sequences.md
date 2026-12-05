# 04 · Runtime Sequences

**Document type:** Architecture: runtime view
**Status:** Living document, checked against the code of v2.0.0
**Last updated:** 2026-12-05

How the containers of [02 · Containers](02-containers.md) and the components of [03 · Components](03-components.md)
work together in the three flows that carry the product: taking a patient in, turning a home reading into an alert on
everyone's screen, and the event choreography that closes the loop between the contexts. Every synchronous step is a
browser request through the BFF; everything after the first commit is an integration event (the topics and their
subscribers are generated in the [event catalog](api-and-event-contracts.md#event-catalog)).

Notation below: `─▶` a synchronous call, `══▶` an integration event through Service Bus, `┄▶` a durable local queue,
**[tx]** one database transaction that also writes the outbox or the inbox.

---

## 1. Discharge to an active care plan

![Discharge to care plan: the coordinator opens a case; care-management stores the case and its activated plan with three events in one transaction; audit and insights record them](../images/runtime/discharge-to-care-plan.png)

*[Interactive diagram](../diagrams/runtime/discharge-to-care-plan.sequence.html) · [dark theme](../images/runtime/discharge-to-care-plan-dark.png)*

```text
SPA (Cora)          ─▶ BFF          POST /api/care-management/v1/cases       session cookie, X-CSRF, Idempotency-Key
BFF                 ─▶ care-mgmt    POST /api/v1/cases                       Bearer token for carebridge-care-management
care-management     [tx]            case (Open → Active) + care plan from the diagnosis's template (Active)
                                    + outbox: case-opened, case-status-changed, care-plan-activated
care-management     ─▶ BFF ─▶ SPA   201 Created, Location, ETag
care-management     ══▶ audit       three hash-chained audit records                                   [tx] inbox
care-management     ══▶ insights    archive + case_state, milestone_state, timeline entries            [tx] inbox
```

- **One transaction.** `OpenCaseHandler`
  ([`Features/OpenCase`](../../src/Contexts/CareManagement/CareManagement.Api/Features/OpenCase/OpenCaseHandler.cs))
  adds the case and its plan, hands the three mapped events to `IIntegrationEventPublisher` and commits once: the case,
  the plan and the events are stored together or not at all. Wolverine sends the envelopes after the commit.
- **Template choice** is the domain's (`CaseIntake.Open`): the template with the longest ICD-10 prefix of the primary
  diagnosis, else `general`. A validation error is `400`; a repeat with the same `Idempotency-Key` replays the first
  response instead of opening a second case.
- **What the user sees next.** The SPA's mutation invalidates the case queries; the case list and detail are read from
  care-management again. The milestones then advance on the scheduler's timer (Pending → Due → Missed, §3).

## 2. A home reading to the dashboard

![Observation to dashboard: a reading is stored, rules raise an alert, coordination creates a task, notifications notify the coordinator, the BFF pushes the changes to the SPA, and insights updates the dashboard](../images/runtime/observation-to-dashboard.png)

*[Interactive diagram](../diagrams/runtime/observation-to-dashboard.sequence.html) · [dark theme](../images/runtime/observation-to-dashboard-dark.png)*

```text
device simulator    ─▶ monitoring   POST /api/v1/observations:batch           client-credentials token (or a user through the BFF)
monitoring          [tx]            observations + outbox: observation-recorded + EvaluateObservationRules
monitoring          ─▶ caller       201 / 200 at once; the rules have not run yet
monitoring          ┄▶ monitoring   rule-evaluation: rules over the stored readings → hits
monitoring          [tx]            alert (de-duplicated per case and rule) + outbox: alert-raised
                                    + if Critical: EscalateAlert scheduled at raised time + 15 min   ┄▶ alert-escalation
monitoring          ══▶ coordination  alert-raised: one task per alert                [tx] + outbox: task-created
monitoring          ══▶ notifications alert-raised: Cora, in-app (+ e-mail for High and Critical)
                                    [tx] notifications + outbox: notification-sent (in-app) + SendNotificationEmail ┄▶ email-delivery
monitoring          ══▶ audit, insights
monitoring          ══▶ BFF         alertChanged      to every role with alerts.read
coordination        ══▶ BFF         taskChanged       to every role with coordination.read
notifications       ══▶ BFF         notificationReceived to the recipient only (in-app notifications)
SPA                 ─▶ BFF ─▶ APIs  invalidated queries re-read: alerts, tasks, inbox; the dashboard after 2 s and 10 s
```

- **Ingestion does not wait for the rules.** `ObservationIngestion` stores the readings, publishes
  `observation-recorded` and stages `EvaluateObservationRules` on the durable local queue `rule-evaluation` in the
  same transaction ([`Features/Shared/ObservationIngestion.cs`](../../src/Contexts/Monitoring/Monitoring.Api/Features/Shared/ObservationIngestion.cs)).
  A batch of up to 500 readings is stored all or nothing.
- **Alerts.** `EvaluateObservationRulesHandler` runs the threshold rules and the weight-gain trend rule; `RuleHitAlerting`
  keeps one current alert per case and rule. A Critical alert schedules its own escalation check; if nobody has
  acknowledged it within the SLA, `alert-escalated` notifies the clinician and the operations manager in-app and by
  e-mail (`Notifications:Routing` in [`appsettings.json`](../../src/Contexts/Notifications/Notifications.Api/appsettings.json)).
- **Fan-out without calls.** Coordination, notifications, audit, insights and the BFF each have their own subscription
  on `alert-raised`; none of them calls monitoring, and a slow or stopped consumer delays only itself. Each context
  consumer applies the event at most once through its inbox and unique indexes (one task per alert, one notification per
  event, recipient and channel, one audit record and one archive row per event id).
- **Live updates are hints.** The BFF turns each event into a PHI-free push of ids, change and severity
  ([`LiveEventRouter.cs`](../../src/Bff/CareBridge.Bff/Live/LiveEventRouter.cs)), addressed by permission or to one
  user; the SPA never renders a push, it invalidates the affected queries and reads the data from the APIs
  ([`app/live/live-updates.ts`](../../src/Frontend/src/app/live/live-updates.ts)). Because insights projects the same
  event on its own subscription, the dashboard is re-read 2 and 10 seconds after an alert or task push, and polled every
  60 seconds while connected (30 while disconnected). Pushes within a second share their refetches.
- **E-mail** is sent from `email-delivery` by `SendNotificationEmailHandler`, retried after 10 seconds, 1, 5 and 15
  minutes, and then marked `Failed`; `notification-sent` is published when the provider accepts it.

The time from a reading to the alert on screen is measured by the k6 alert probe and broken down span by span in the
trace waterfall of [05 · Quality Attributes](05-quality-attributes.md).

## 3. Event choreography between the contexts

![Event choreography: milestone-missed raises an alert, the alert becomes a task, completing the task completes the milestone; appointment events complete milestones and notify the coordinator](../images/runtime/event-choreography.png)

*[Interactive diagram](../diagrams/runtime/event-choreography.dataflow.html) · [dark theme](../images/runtime/event-choreography-dark.png)*

No context orchestrates another; each reacts to the facts it subscribes to (the subscriptions are in
[`AppHost.cs`](../../src/AppHost/CareBridge.AppHost/AppHost.cs)).

| # | Producer → event | Consumer and what it does |
|---|---|---|
| 1 | care-management (milestone scheduler) → `milestone-missed` | **monitoring** raises one `MissedMilestone` alert per milestone (`Features/RaiseMissedMilestoneAlerts`) |
| 2 | monitoring → `alert-raised` | **coordination** creates the follow-up task and copies the milestone's id onto it (`Features/CreateAlertTasks`); **notifications** notifies the coordinator |
| 3 | coordination → `task-completed` (with `milestoneId`) | **care-management** completes the milestone, a missed one too, and publishes `milestone-completed` (`Features/CompleteMilestoneFromCoordination`) |
| 4 | coordination → `appointment-completed` (with `milestoneId`) | **care-management** completes the milestone the same way |
| 5 | coordination (missed-appointment check, start + 4 h) → `appointment-missed` | **notifications** notifies the coordinator in-app |
| 6 | every context → every event | **audit** appends a hash-chained record; **insights** archives and projects it |
| 7 | monitoring, coordination, notifications → alert, task and notification events | **BFF** pushes to the signed-in users (§2) |

Every step is a separate transaction in a separate context, so the loop is eventually consistent: a milestone missed
in care-management becomes an alert, a task, a completed task and a completed milestone without any context reading
another's data. A message that keeps failing is retried in process and then lands in the consumer's
`wolverine_dead_letters`, where the dead-letter monitor reports it
([messaging §8](../developer/messaging.md#8-dead-letters)); it does not block the other consumers of the same topic.

## Other flows

| Flow | Where it is described |
|---|---|
| Sign-in, token per audience, refresh and sign-out | [Identity and access](identity.md) |
| One-click demo sign-in (local demo runs only) | [BFF README, demo sign-in](../../src/Bff/CareBridge.Bff/README.md#demo-sign-in), [ADR-018](../decisions/018-identity-oidc-bff.md) |
| A case read audited as `patient-record-accessed` | [Audit log §7](audit-log.md) |
| Audit chain verification and export | [Audit log](audit-log.md), [audit README](../../src/Contexts/Audit/README.md) |
| Projection rebuild from the event archive | [insights README](../../src/Contexts/Insights/README.md) |
| Start-up order and migrations | [02 · Containers](02-containers.md#start-up-order) |
