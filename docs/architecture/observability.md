# Observability

**Document type:** Observability architecture
**Status:** Living document
**Last updated:** 2026-12-05

This document describes how CareBridge is observed in operation — what signals are emitted, how they are collected, and how engineers use them to understand system health and investigate issues. For the runbooks (local stack and Azure), see [docs/runbooks](../runbooks/README.md). How the code emits telemetry today (ServiceDefaults, the `CareBridge.*` meters, trace context through messages, PHI rules, the Aspire dashboard) is in the developer guide [docs/developer/observability.md](../developer/observability.md).

---

## Azure Monitor in the deployed demo (#96)

What the Azure templates in `infra/azure` provision for operating the demo, and what they read. This is the v2 design;
the sections after it are the v0.6 design (Grafana, Prometheus, AKS) kept for reference. CareBridge is never deployed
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
| Client spans (HTTP, Npgsql, Service Bus, Wolverine) | `AppDependencies` | Failed dependency calls per service |
| Metrics of the `CareBridge.*` and `Wolverine` meters | `AppMetrics`: `Name` is the instrument, `Sum` and `ItemCount` per export interval, `Properties` holds the tags | Domain metrics, dead letters, Wolverine throughput |
| Logs | `AppTraces` | Investigation (KQL) |
| Availability test | `AppAvailabilityResults` | Availability SLO |

`ItemCount` restores counts when traces are sampled; every query sums it instead of counting rows.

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
[runbooks index](../runbooks/README.md#alert-or-symptom-to-runbook). The table in [Alerts](#alerts) below is the v0.6
design.

---

## Observability Goals

1. Understand system health at a glance from a single Grafana dashboard.
2. Trace any user action or event end-to-end across services using a correlation ID.
3. Detect degradation (latency increase, error rate spike, queue backup) before users report it.
4. Investigate incidents without SSH-ing into pods or reading raw container logs.
5. Prove SLA compliance with measurable SLIs and error budget tracking.

---

## Logging Strategy

### Stack
Application code → `Microsoft.Extensions.Logging` (source-generated `[LoggerMessage]`) → OpenTelemetry log exporter (OTLP) → OTEL Collector → Azure Monitor Logs (Log Analytics workspace). Serilog was removed in #42.

### Structured Log Format
Every log entry is structured JSON with consistent fields:

```json
{
  "timestamp": "2026-03-27T14:30:00.123Z",
  "level": "Information",
  "messageTemplate": "Observation {ObservationId} processed for case {CaseId}",
  "properties": {
    "observationId": "obs-7890",
    "caseId": "case-5678",
    "observationType": "blood-pressure",
    "serviceId": "observation-service",
    "correlationId": "corr-3456",
    "traceId": "abc123def456",
    "spanId": "789ghi"
  }
}
```

### Log Levels

| Level | Usage | Example |
|---|---|---|
| Debug | Detailed diagnostic, dev only | "Evaluating rule {ruleId} against observation {obsId}" |
| Information | Normal operational events | "Case created: {caseId}" |
| Warning | Degraded but functional | "Service Bus consumer retry attempt 2/5 for message {msgId}" |
| Error | Failures needing attention | "Failed to write audit event: Cosmos DB returned 429" |
| Critical | System-level failures | "SQL connection pool exhausted, service unhealthy" |

### Log Hygiene
- No patient names, identifiers, observation values, or tokens in logs. See [Security — Logging Hygiene](security-and-compliance.md#logging-hygiene).
- Correlation IDs in every log entry for cross-service tracing.
- Service ID in every entry for filtering.

### KQL Query Examples

```kql
// Find all errors for a specific case in the last hour
AppTraces
| where TimeGenerated > ago(1h)
| where Properties.caseId == "case-5678"
| where SeverityLevel >= 3
| project TimeGenerated, Message, Properties.serviceId, Properties.correlationId

// Service Bus processing latency by service
AppMetrics
| where Name == "servicebus.processing.duration"
| summarize avg(Sum) by bin(TimeGenerated, 5m), tostring(Properties.serviceId)
| render timechart

// Top 10 error messages in the last 24 hours
AppTraces
| where TimeGenerated > ago(24h)
| where SeverityLevel >= 3
| summarize count() by Message
| top 10 by count_
```

---

## Metrics Strategy

### Instrumentation
OpenTelemetry Metrics SDK in each service → Prometheus exposition format on `/metrics` → Managed Prometheus scrapes → Managed Grafana visualizes.

### Standard HTTP Metrics (All API Services)

| Metric | Type | Labels |
|---|---|---|
| `http_server_request_duration_seconds` | Histogram | method, route, status_code |
| `http_server_active_requests` | Gauge | method, route |
| `http_client_request_duration_seconds` | Histogram | method, host, status_code |

### Custom Business Metrics

The implemented instruments follow the OpenTelemetry naming conventions (`carebridge.cases.opened` on the `CareBridge.CareManagement` meter; the Prometheus exporter adds the `_total` suffix). The catalog and naming rules are in [docs/developer/observability.md](../developer/observability.md#4-metric-conventions); the names below are the planned set.

| Metric | Service | Type | Description |
|---|---|---|---|
| `carebridge_cases_opened_total` | Care-management context (replaced the Case Service, #68) | Counter | Total cases opened at intake |
| `carebridge_observations_recorded_total` | Monitoring context (replaced the Observation Service, #76) | Counter | Observations recorded, labeled by source (the v0.6 `carebridge_observations_ingested_total`) |
| `carebridge_observations_rejected_total` | Monitoring context (replaced the Observation Service, #76) | Counter | Rejected observations (validation failure); planned, not recorded yet |
| `carebridge_alerts_raised_total` | Monitoring context (replaced the Care-Gap Engine, #76) | Counter | Alerts raised, labeled by type and severity |
| `carebridge_tasks_created_total` | Coordination context (replaced the Task Service, #83) | Counter | Tasks created, labeled by type and priority |
| `carebridge_tasks_overdue_gauge` | Coordination context (replaced the Task Service, #83) | Gauge | Current overdue task count; planned (the context exports `carebridge.tasks.count` by status instead) |
| `carebridge_notifications_sent_total` | Notifications context (replaced the Notification Service, #83) | Counter | Notifications delivered, labeled by channel (`carebridge.notifications.delivered`; failed attempts are `carebridge.delivery_attempts.failed`) |
| `carebridge_audit_events_written_total` | Audit Service | Counter | Audit events stored |
| `carebridge_readmodel_update_lag_seconds` | Reporting Service | Histogram | Time between event timestamp and read model update |

### Infrastructure Metrics (Via Container Insights + Prometheus)
- Pod CPU/memory usage, restart count, OOM kills
- Node CPU/memory/disk utilization
- HPA current/desired replica count
- Service Bus queue depth, DLQ count per subscription (via Azure Monitor metrics exporter)

---

## Tracing Strategy

### Stack
OpenTelemetry Tracing SDK → automatic instrumentation for ASP.NET Core, HttpClient, EF Core, Azure Service Bus SDK → OTLP exporter → Azure Monitor / Application Insights

### What Gets Traced
- Every HTTP request through the BFF and backend services (automatic)
- Every outbound HTTP call (automatic)
- Every SQL query via EF Core (automatic)
- Every Service Bus message send and receive (automatic via Azure SDK instrumentation)
- Custom spans for business logic (e.g., "evaluate-care-gap-rules", "render-notification-template")

### Trace Propagation
- **W3C TraceContext** standard for HTTP calls (automatic via OpenTelemetry).
- **Service Bus:** Wolverine writes the W3C trace context into the message's application properties (`parent-id`), and the consumer's handler span continues the producer's trace.

### Application Map
Application Insights automatically builds a dependency map showing:
- Which services call which other services
- Call volume and failure rate per dependency edge
- External dependency health (SQL, Cosmos DB, Service Bus)

---

## Correlation ID Propagation

```mermaid
sequenceDiagram
    participant Client
    participant BFF
    participant CS as Case Service
    participant SB as Service Bus
    participant CGE as Care-Gap Engine
    participant AUD as Audit Service

    Client->>BFF: POST /api/v1/cases<br/>X-Correlation-ID: corr-001
    BFF->>CS: POST /cases<br/>X-Correlation-ID: corr-001
    CS->>SB: Publish CaseCreated<br/>correlationId: corr-001
    SB->>CGE: CaseCreated<br/>correlationId: corr-001
    SB->>AUD: CaseCreated<br/>correlationId: corr-001
    AUD->>AUD: Store audit event<br/>correlationId: corr-001
```

The Case Service in this diagram is the v0.6 design; it was deleted at the care-management cutover (#68). Case intake
now goes through the BFF to the care-management context, which publishes `CaseOpened` to the v2 broker. The Care-Gap
Engine was deleted at the monitoring cutover (#76); the monitoring context raises alerts from observations and missed
milestones. The traces that run today are described in the
[developer guide](../developer/observability.md#6-seeing-it-in-the-aspire-dashboard).

- **Origin:** The BFF generates a correlation ID for every incoming request (or uses the client-provided `X-Correlation-ID` header).
- **Sync propagation:** Passed as an HTTP header to all downstream service calls.
- **Async propagation:** Included as a Service Bus message application property (`correlationId`).
- **Storage:** Stored in every audit event, enabling end-to-end queries like "show me everything that happened because of this discharge intake."
- **Relationship to OpenTelemetry traceId:** The correlation ID is a business-level identifier. The traceId is an infrastructure-level identifier. Both are logged, but the correlation ID persists across async boundaries where trace context may start a new trace.

---

## Dashboards

### Grafana Dashboard Inventory

| Dashboard | Audience | Key Panels |
|---|---|---|
| **Platform Overview** | All engineers | Request rate, error rate (%), p50/p95/p99 latency per service, active pod count |
| **Service Bus Health** | On-call, platform team | Queue depth per topic, DLQ count per subscription, consumer processing rate, message age |
| **Business Metrics** | Product, operations | Cases created/day, alerts raised/day (by severity), tasks overdue count, notification success rate, observation ingestion rate |
| **AKS Health** | Platform team | Pod restarts (last 1h), CPU/memory per node, HPA state (current vs max replicas), OOM kill count |
| **Cosmos DB** | Platform team | RU consumption, 429 throttle rate, request latency p50/p99, document count |
| **SQL Health** | Platform team | DTU utilization (elastic pool), active connections per database, query duration p95, deadlock count |

### Azure Portal Views
- **Application Insights → Application Map:** Visual service dependency graph with health indicators.
- **Application Insights → Transaction Search:** End-to-end transaction view by trace ID or correlation ID.
- **Application Insights → Failures:** Aggregated exception analysis by service and exception type.

---

## Alerts

| Alert | Condition | Severity | Action |
|---|---|---|---|
| DLQ messages detected | Any DLQ count > 0 for any subscription | Warning | Investigate via the [dead-letter replay runbook](../runbooks/dead-letter-replay.md) |
| High error rate | Error rate > 5% for any service over 5 min | Critical | Check service health, recent deployments |
| High p95 latency | p95 > 2x baseline for any API service over 5 min | Warning | Check downstream dependencies, resource pressure |
| Pod restart loop | Pod restart count > 3 in 5 min | Critical | Check pod logs, OOM kill events, startup probe failures |
| HPA at max replicas | HPA at maxReplicas for > 10 min | Warning | Review scaling config, consider increasing limits |
| SQL DTU exhaustion | Elastic pool DTU > 90% for 10 min | Warning | Review query patterns, consider scaling pool |
| Cosmos DB throttling | 429 response rate > 1% over 5 min | Warning | Review RU consumption, optimize queries or scale |
| Alert generation stopped | Zero alerts raised in 1 hour (during active cases) | Warning | Check the monitoring context's health, its `rule-evaluation` queue and its dead letters (the Care-Gap Engine until #76) |

Alerts route to email and Teams webhook (simulated for portfolio). In production, they would integrate with PagerDuty or Opsgenie.

---

## SLI/SLO Suggestions

The v2 SLOs that are implemented, availability 99.5 % and BFF latency p95 < 500 ms in demo hours with burn-rate alerts
(#96), are defined in [quality attributes](05-quality-attributes.md#service-level-objectives), next to the
[performance budgets](05-quality-attributes.md#performance-budgets) that k6 checks on a CI runner (#91). The table below
is the v0.6 list of suggestions.

| SLI | Measurement | SLO Target | Error Budget (Monthly) |
|---|---|---|---|
| **API Availability** | Successful responses (2xx, 4xx) / total requests | 99.5% | ~3.6 hours of downtime or equivalent error volume |
| **Case Page Latency** | p95 response time for GET /cases/{id} | < 500ms | 5% of requests may exceed 500ms |
| **Dashboard Latency** | p95 response time for GET /dashboard/summary | < 2s | 5% of requests may exceed 2s |
| **Alert Freshness** | Time from abnormal observation to AlertRaised event | < 30s (p95) | 5% of alerts may take longer |
| **Event Processing Freshness** | Lag between event publish and read model update | < 60s (p95) | 5% may lag longer |
| **Notification Delivery** | Successful delivery / total send attempts | 99% | 1% may fail (retried or DLQ) |

### Error Budget Example
- **API Availability SLO: 99.5%**
- Monthly request budget (assuming 1M requests/month): 5,000 allowed failures.
- If 3,000 failures are consumed by Day 15, the team should prioritize reliability work over feature development for the remainder of the month.
- Error budget is tracked on the Platform Overview dashboard.

---

## Operational Troubleshooting Flows

These flows are the v0.6 design (Grafana, Cosmos DB, the deleted services). The v2 procedures, for the local stack and
for Azure Container Apps, are the [runbooks](../runbooks/README.md): [service degradation](../runbooks/service-degradation.md)
for a slow or failing service, [high alert volume](../runbooks/high-alert-volume.md) for alerts, and the
[incident response toolbox](../runbooks/incident-response.md#toolbox) for where to look.

### "Dashboard is slow"

1. Open **Platform Overview** dashboard → check Reporting Service p95 latency.
2. If Reporting Service is slow → check **Cosmos DB** dashboard → RU consumption and 429 rate.
3. If Cosmos is throttled → check recent read model queries for inefficient cross-partition scans.
4. If Cosmos is fine → check Reporting Service pod CPU/memory → possible resource pressure.
5. If pods are healthy → check BFF → Reporting Service network latency (Application Insights dependency map).

### "Alerts are not firing"

This flow is the v0.6 design: the Observation Service and the Care-Gap Engine were deleted at the monitoring cutover
(#76). The monitoring context records the reading and evaluates the rules itself, on its durable local queue
`rule-evaluation` (no broker hop); see the [high alert volume runbook](../runbooks/high-alert-volume.md) and the
[monitoring README](../../src/Contexts/Monitoring/README.md#evaluation-pipeline).

1. Check **Business Metrics** dashboard → alert generation rate. Is it zero?
2. Check **Service Bus Health** → Care-Gap Engine subscription queue depth. Is it growing?
3. If queue is growing → Care-Gap Engine consumer is down or slow. Check pod status and logs.
4. If queue is empty → check Observation Service. Are observations being published?
5. Check **Service Bus Health** → observation-events topic message rate.
6. If observations are flowing → check Care-Gap Engine rule configuration. Are rules active?

### "Missing notification"

This flow is the v0.6 design: the Notification Service was deleted at the coordination cutover (#83). The
notifications context consumes `AlertRaised` and `AlertEscalated` from the v2 broker, keeps an in-app inbox and sends
e-mail (Mailpit locally); see the [notifications README](../../src/Contexts/Notifications/README.md). It sends nothing
for appointments or milestones yet.

1. Get the correlation ID from the triggering event (e.g., AlertRaised event).
2. Search Application Insights → Transaction Search → filter by correlation ID.
3. Trace: AlertRaised → Notification Service consumer → delivery attempt → result.
4. If no Notification Service span → check notification-events subscription DLQ.
5. If delivery attempt failed → check delivery log in Notification Service → error detail.
6. If template rendering failed → check template configuration for the event type.

---

## Dead-Letter Queue Visibility

### Monitoring
- **Grafana panel:** DLQ message count per Service Bus subscription, updated every 30 seconds.
- **Azure Monitor alert:** Fires when any DLQ count > 0. In v2 these are the metric alert
  `cb-<env>-servicebus-dead-letters` on the broker, per topic rather than per subscription, and the log alert
  `cb-<env>-wolverine-dead-letters` on each context's `wolverine_dead_letters` table (#278, [above](#alerts-in-azure)).

### Investigation
```bash
# View DLQ messages in Azure Portal:
# Service Bus → Topic → Subscription → Dead-letter queue → Peek messages

# Or via Azure CLI:
az servicebus topic subscription show \
  --resource-group rg-carebridge-prod \
  --namespace-name sb-carebridge-prod \
  --topic-name task-events \
  --name audit-service-sub \
  --query "countDetails.deadLetterMessageCount"
```

### Resolution
DLQ messages are inspected manually and either:
1. **Replayed** after fixing the root cause (consumer bug, downstream outage).
2. **Discarded** with an audit note if the message is permanently invalid.

No automatic DLQ replay: an operator replays or purges with the dead-letter tool (`tools/DeadLetters`, #92). See the [dead-letter replay runbook](../runbooks/dead-letter-replay.md).

---

## Synthetic Monitoring Ideas

For production readiness, consider implementing:

1. **End-to-end canary:** Scheduled job that creates a synthetic observation every 5 minutes and verifies the full pipeline completes (observation → alert → task creation) within the expected SLO window. If the canary observation doesn't result in a task within 60 seconds, fire an alert.

2. **Health endpoint canary:** External monitor (Azure Monitor availability test) that hits the BFF `/healthz` endpoint every minute from outside the cluster. Detects ingress or DNS failures.

3. **Read model freshness check:** Scheduled query that compares the latest event timestamp in Service Bus with the latest update timestamp in the Cosmos DB read model. If the gap exceeds 5 minutes, fire a staleness alert.

These are documented as future improvements, not current implementations.

---

## What Engineers Should See During an Incident

When something breaks, an on-call engineer should be able to answer these questions within 5 minutes using dashboards and logs alone:

| Question | Where to Look |
|---|---|
| Which service is affected? | Platform Overview → error rate per service |
| When did it start? | Platform Overview → error rate timeline |
| Was there a recent deployment? | GitHub Actions → deployment history |
| Is it a dependency issue? | Application Insights → Application Map (red dependency edges) |
| Are messages backing up? | Service Bus Health → queue depth and DLQ panels |
| Are pods healthy? | AKS Health → restart count, OOM kills, CPU/memory |
| What does the error look like? | Log Analytics → KQL query by service + error level + time range |
| What user action triggered it? | Application Insights → Transaction Search by correlation ID |

No `kubectl exec` or pod log streaming should be needed for initial triage. If the dashboards and logs don't answer the question, that's an observability gap to fix.
