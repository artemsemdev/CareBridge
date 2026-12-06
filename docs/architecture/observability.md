# Observability

**Document type:** Observability architecture
**Status:** Living document
**Last updated:** 2026-12-06

This document describes how CareBridge is observed in operation — what signals are emitted, how they are collected, and how engineers use them to understand system health and investigate issues. For the runbooks (local stack and Azure), see [docs/runbooks](../runbooks/README.md). How the code emits telemetry today (ServiceDefaults, the `CareBridge.*` meters, trace context through messages, PHI rules, the Aspire dashboard) is in the developer guide [docs/developer/observability.md](../developer/observability.md).

---

## Azure Monitor in the deployed demo (#96)

What the Azure templates in `infra/azure` provision for operating the demo, and what they read. The v0.6 design that
stood after this section (Grafana, Prometheus, AKS) is archived in
[docs/archive/v0.6/architecture/observability.md](../archive/v0.6/architecture/observability.md). CareBridge is never deployed
from this repository, so none of it runs against a real subscription; it is compiled, linted and tested offline
([Azure landing zone](../deployment/azure.md#how-it-is-verified-locally)).

| Piece | Module in `infra/azure` | What it is |
|---|---|---|
| Export | every app module (`APPLICATIONINSIGHTS_CONNECTION_STRING`) | The AppHost gives the BFF and the six context APIs the connection string of the workspace-based Application Insights `cb-<env>-appi`; ServiceDefaults then adds the Azure Monitor exporter (`UseAzureMonitorExporter`) next to OTLP. Locally the variable is never set, so `aspire run` sends nothing to Azure. The migration jobs are left out. |
| Action group | `alert-routing/` | `cb-<env>-ag-ops`, notified by every alert. Its e-mail receiver is the deployment input `CAREBRIDGE_ALERT_EMAIL` (parameter `alert-email`); without it there is no receiver. |
| SLOs | `slo-alerts/` | The standard availability test `cb-<env>-webtest-bff` and six burn-rate alerts, defined in [quality attributes](05-quality-attributes.md#service-level-objectives). |
| Workbook | `workbook/` | **CareBridge operations (cb-&lt;env&gt;)**: RED per service, the SLOs, the availability test, the domain metrics and messaging health. |

### How the signals land in the workspace

| OpenTelemetry signal | Table | Used for |
|---|---|---|
| Server spans (ASP.NET Core) | `AppRequests`: `AppRoleName` is the service (`bff`, `care-management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights`), `ResultCode`, `DurationMs`, `ItemCount` | RED per service; both SLOs |
| Consumer spans of the BFF's live relay (`CareBridge.Bff.Live`, #301) | `AppRequests` of `bff` with `ResultCode` `0` and no `Url`; the push spans under them `AppDependencies` | RED of the BFF (they add to its rate, never to its 5xx errors); the availability SLO keeps the rows with a `Url`, the HTTP requests, and the latency SLO those under `/api/` |
| Client, producer and internal spans (HTTP, Npgsql, Service Bus, Wolverine, the live pushes) | `AppDependencies` | Failed dependency calls per service |
| Metrics of the `CareBridge.*` and `Wolverine` meters | `AppMetrics`: `Name` is the instrument, `Sum` and `ItemCount` per export interval, `Properties` holds the tags | Domain metrics, dead letters, Wolverine throughput |
| Logs | `AppTraces` | Investigation (KQL) |
| Availability test | `AppAvailabilityResults` | Availability SLO |

`ItemCount` restores counts when traces are sampled; every query sums it instead of counting rows.

An event's trace ends at the browser push: the BFF's live relay continues the trace of the span that published the
event and records each SignalR push under it (#301), so an alert can be followed from the reading to `alertChanged`
in one trace, in the Aspire dashboard as in Application Insights
([developer guide](../developer/observability.md#the-bffs-live-relay)).

### Metric catalog: what the workbook charts

The instruments the code defines, by meter. `AppHostAzureMonitorTests` (in `tests/CareBridge.AppHost.Tests`) fails when
the code adds an instrument without a workbook panel, or the workbook queries a name the code does not define.

| Meter | Instruments (tags) |
|---|---|
| `CareBridge.Monitoring` | `carebridge.observations.recorded` (`carebridge.observation.source`), `carebridge.rule_hits.recorded` (`carebridge.rule.kind`, `carebridge.rule_hit.severity`), `carebridge.rule_hits.deduplicated` (`carebridge.deduplication.outcome`), `carebridge.alerts.raised` (`carebridge.alert.type`, `carebridge.alert.severity`), `carebridge.alerts.transitioned` (`carebridge.alert.action`) |
| `CareBridge.CareManagement` | `carebridge.cases.opened`, `carebridge.cases.transitioned` (`carebridge.case.status`), `carebridge.milestones.transitioned` (`carebridge.milestone.status`), `carebridge.care_plans.completed`, `carebridge.milestone_completions.received` (`carebridge.completion.source`, `carebridge.completion.outcome`) |
| `CareBridge.Coordination` | `carebridge.tasks.created` (`carebridge.task.type`, `carebridge.task.priority`), `carebridge.tasks.assigned`, `carebridge.tasks.transitioned` (`carebridge.task.action`), `carebridge.appointments.created` (`carebridge.appointment.type`), `carebridge.appointments.transitioned` (`carebridge.appointment.action`), `carebridge.appointments.missed` (`carebridge.appointment.missed_reason`) |
| `CareBridge.Notifications` | `carebridge.notifications.created` (`carebridge.notification.channel`, `carebridge.notification.kind`), `carebridge.notifications.delivered` (`carebridge.notification.channel`), `carebridge.delivery_attempts.failed` (`carebridge.delivery_attempt.outcome`) |
| `CareBridge.Audit` | `carebridge.audit_records.appended`, `carebridge.audit_chain.verifications` (`carebridge.audit_chain.outcome`) |
| `CareBridge.Insights` | `carebridge.events.projected` (`carebridge.event.category`), `carebridge.events.skipped` (`carebridge.event.category`) |
| `CareBridge.Bff.Live` | `carebridge.bff.live.pushes` (`carebridge.live.method`) |
| `CareBridge.Bff.AccessAudit` | `carebridge.bff.access_audit.events` (`carebridge.access_audit.outcome`) |
| `CareBridge.Messaging` | `carebridge.messaging.dead_letters`, a gauge (`carebridge.dead_letter.store`, `messaging.destination.subscription.name`) |
| `Wolverine` (WolverineFx 6.67) | `wolverine-messages-succeeded`, `wolverine-execution-failure`, `wolverine-messages-sent`, `wolverine-dead-letter-queue`, `wolverine-execution-time`, `wolverine-inbox-count`, `wolverine-outbox-count`, `wolverine-scheduled-count` |

The same names appear in the Aspire dashboard (Metrics) when the stack runs locally, which is how the workbook's
queries are checked against real telemetry without Azure: run the AppHost, use the demo, and every name above that has
seen activity shows up under its service.

### Alerts in Azure

The SLO burn-rate alerts are the alerting of the deployed demo (severities 1 to 3, [quality attributes](05-quality-attributes.md#burn-rate-alerts)),
with two **dead-letter alerts** next to them (#278, severity 3, the same action group, the
[dead-letter replay runbook](../runbooks/dead-letter-replay.md) in their description,
[quality attributes](05-quality-attributes.md#dead-letter-alerts)), the follow-up the game day of #98 proposed
([decision](../runbooks/game-days/2026-12-05-insights-database-unavailable.md#follow-ups)):

- `cb-<env>-servicebus-dead-letters`, a metric alert on the Service Bus namespace's `DeadletteredMessages` (maximum,
  split by topic, above 0 over 15 minutes). It sees the broker's dead-letter sub-queues, which a running context
  drains, so it catches above all a context that is down or scaled to zero.
- `cb-<env>-wolverine-dead-letters`, a log alert every 15 minutes on `AppMetrics`: the latest
  `carebridge.messaging.dead_letters` value of each context for the store `wolverine` is above 0. It catches handler
  failures, but only while the context runs and exports the gauge; when the context scales to zero the alert resolves
  with the rows still in the table.

The audit chain's `broken` outcome and dropped access-audit events are charted in the workbook without an alert rule;
each would cost a log alert rule ($0.50–1.50 a month). Which runbook answers which alert is in the
[runbooks index](../runbooks/README.md#alert-or-symptom-to-runbook).
