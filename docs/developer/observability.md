# Observability

**Document type:** Developer guide
**Last updated:** 2026-12-06

This guide describes the telemetry a CareBridge process emits and the rules for adding to it: logs, metrics and traces
through OpenTelemetry, W3C trace context through messages, the `CareBridge.*` domain metrics, and what must never appear
in a log line, a span or a metric. It implements [#42](https://github.com/artemsemdev/CareBridge/issues/42) (fixes
finding F8 in the [rewrite plan](../v2/rewrite-plan.md)). The target production pipeline (Azure Monitor, Grafana,
alerts) is described in [docs/architecture/observability.md](../architecture/observability.md).

---

## 1. The pieces

| Piece | Where | What it does |
|---|---|---|
| `ConfigureOpenTelemetry()` | `src/ServiceDefaults/CareBridge.ServiceDefaults/` | Logs, metrics and traces, the resource, the OTLP exporter. Every service calls it through `AddServiceDefaults()` |
| `CareBridge.BuildingBlocks.Observability` | `src/BuildingBlocks/CareBridge.BuildingBlocks.Observability/` | Telemetry names (`CareBridge.*`), metric conventions and their checks (`MetricConventions`, `CreateCareBridgeMeter`, `CreateCareBridgeCounter`, `MetricTagKey`). Depends only on `OpenTelemetry.Api` |

**Why a building block and not more ServiceDefaults.** ServiceDefaults is the host's wiring: exporters, instrumentation
packages, health checks. A bounded context's domain and handlers need only names and conventions, so those live in a
small library that depends on `OpenTelemetry.Api` and nothing else. A context references the block to create its meter
and its spans; it never references the SDK or an exporter. ServiceDefaults registers the block's wildcards
(`CareBridgeTelemetry.ActivitySourceWildcard` and `MeterWildcard`, both `CareBridge.*`), so a new meter or
`ActivitySource` named `CareBridge.<Area>` is exported without any change to the host.

---

## 2. Signals

`ConfigureOpenTelemetry()` (called by `AddServiceDefaults()`) sets up:

| Signal | Sources |
|---|---|
| **Logs** | Every `ILogger` category through the OpenTelemetry logging provider, with the formatted message and the scopes as attributes. Each record carries the trace and span id of the span it was written in |
| **Metrics** | ASP.NET Core, `HttpClient`, .NET runtime, Wolverine, every `CareBridge.*` meter |
| **Traces** | ASP.NET Core server spans (health probes excluded), `HttpClient` client spans, Wolverine, every `CareBridge.*` source |
| **Resource** | `service.name` from `OTEL_SERVICE_NAME` (the Aspire resource name; the application name when unset), `service.instance.id`, `deployment.environment.name` |

The OTLP exporter is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. The Aspire AppHost sets it for every project,
so all three signals go to the dashboard. Without it (unit tests, a plain `dotnet run`), nothing is exported and the
console logger still writes to standard output.

**Log levels** are set in `appsettings.json` under `Logging:LogLevel`, as in any ASP.NET Core application. Every service
uses `Default: Information` and `Microsoft.AspNetCore: Warning`. Use `Logging:OpenTelemetry:LogLevel` to filter only what is exported.

**No Serilog.** Serilog replaces the logging providers, so the OpenTelemetry log exporter would never see the logs (the
v0.6 services had that problem). No project uses it, and it is not in `Directory.Packages.props`. Requests are recorded
by the ASP.NET Core server spans and the `http.server.request.duration` metric.

### Writing a log line

Use the source-generated `[LoggerMessage]` pattern. The analyzers CA1848 and CA1873 enforce it everywhere.

```csharp
public sealed partial class AlertRaisedHandler(ILogger<AlertRaisedHandler> logger)
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Task {TaskId} created for alert {AlertId} on case {CaseId}")]
    private static partial void LogTaskCreated(ILogger logger, Guid taskId, Guid alertId, Guid caseId);
}
```

Message templates use PascalCase placeholders, and every placeholder is an id, an enum or a count (section 5).

---

## 3. Trace propagation through messages

A trace starts at the first HTTP request and continues through every message that request causes. Every hop carries
the W3C trace context (`traceparent`, `tracestate`, and `baggage` when set).

### Wolverine over Azure Service Bus

Wolverine does this itself, and ServiceDefaults registers its `ActivitySource` and meter (`Wolverine`). When a handler
or endpoint publishes, Wolverine writes the current span's `traceparent` into the envelope (`parent-id`, sent as a
Service Bus application property). The consumer starts its handler span from it. `TracePropagationTests` in
`tests/BuildingBlocks.Messaging.Tests` asserts this span tree, captured from the sample producer and consumer:

```text
POST /intakes                                   Server    Microsoft.AspNetCore   (producer service)
├── send                                        Producer  Wolverine              (outbox → Service Bus)
└── carebridge.sample-producer.intake-registered.v1
                                                Internal  Wolverine              (consumer service, handler)
```

All three spans share one trace id, so the dashboard shows the request, the send and the handler in one trace. Two
details differ from the OpenTelemetry messaging conventions:

- The handler span is a child of the **request span**, not of the `send` span. The event is stored in the outbox with
  the context that was current when it was published; Wolverine's producer span starts later, when the outbox relays it.
- The handler span's kind is `Internal`, not `Consumer`. It carries `message.handler`, `messaging.message_type`,
  `messaging.message_id` and `messaging.conversation_id`.

The Azure SDK's own Service Bus spans are not enabled: they are experimental and need the
`Azure.Experimental.EnableActivitySource` switch. Wolverine's spans already cover the send and the handling.

### The BFF's live relay

The BFF reads its `bff` subscriptions with a plain `ServiceBusProcessor`, not Wolverine
([ADR-020](../decisions/020-live-updates-signalr-in-the-bff.md)), so it continues the trace itself (#301,
[`LiveTracing`](../../src/Bff/CareBridge.Bff/Live/LiveTracing.cs)). Its source is `CareBridge.Bff.Live`, which the
`CareBridge.*` registration already exports. For each message:

```text
Monitoring.Api.Features.EvaluateRules.EvaluateObservationRules
                                                Internal  Wolverine              (monitoring: raises the alert)
├── send                                        Producer  Wolverine              (monitoring: outbox → Service Bus)
├── carebridge.monitoring.alert-raised.v1       Internal  Wolverine              (coordination, notifications, ...)
└── process carebridge.monitoring.alert-raised.v1
                                                Consumer  CareBridge.Bff.Live    (bff)
    └── push alertChanged                       Producer  CareBridge.Bff.Live    (bff: SignalR send to the groups)
```

The tree is from a local `aspire run` (2026-12-06): one heart rate of 135 /min posted with a `traceparent`. The BFF's
spans for `task-created` and `notification-sent` hang the same way under coordination's and notifications' handlers, so
all three pushes (`alertChanged`, `taskChanged`, `notificationReceived`) are spans of the reading's trace.

- **The parent** is the first W3C trace context the message carries: Wolverine's `parent-id`, then `traceparent` (with
  `tracestate`), then the Azure SDK's `Diagnostic-Id`. Wolverine's comes first because it is the span that published
  the event, the one the contexts' handlers continue; the Azure SDK writes `Diagnostic-Id` from whatever span is current
  when Wolverine's background sender batches the message. A message without one starts a new trace, never the span
  that happens to be current in the processor's receive loop.
- **The consumer span** `process <topic>` carries `messaging.system` (`servicebus`), `messaging.operation.type`
  (`process`), `messaging.destination.name` (the topic), `messaging.destination.subscription.name` (`bff`),
  `messaging.message.id`, `messaging.servicebus.message.delivery_count` and `carebridge.live.pushes`. A malformed body
  (dead-lettered) or a failed push ends it with status `Error` and `error.type`.
- **Each push** `push <method>` (`alertChanged`, `taskChanged`, `notificationReceived`) carries `carebridge.live.method`,
  `carebridge.live.audience` and `carebridge.live.group_count`. The audience names role groups (`role:CareCoordinator`)
  and a user's group only by its kind (`user`, `user-id`): no subject, no user id, no payload.

`LiveTracingTests` in `tests/Bff.Tests` hands messages to the listener in the real BFF host and reads the spans from the
tracer provider ServiceDefaults builds.

---

## 4. Metric conventions

`MetricConventions` holds the rules, and `CreateCareBridgeMeter`, `CreateCareBridgeCounter` and `MetricTagKey.Create`
check them when the meter, instrument or tag key is created. A metric that breaks a rule fails at start-up and in the
unit tests.

| Rule | Example |
|---|---|
| Meters are named `CareBridge.<Area>` (PascalCase segments), one per bounded context | `CareBridge.Monitoring` |
| Instruments are named `carebridge.<things>.<what happened>`: lower case, dot-separated, `_` inside a segment, at least three segments | `carebridge.alerts.raised` |
| Counters count events in the past tense; no `_total` suffix (the Prometheus exporter adds it) | `carebridge.cases.opened` |
| Units are UCUM: `{thing}` for counts, `s` for durations, `By` for sizes, `1` for ratios | `{alert}` |
| Tag keys are lower case and dot-separated, `carebridge.<entity>.<attribute>` | `carebridge.alert.severity` |
| Tag values come from a bounded set: an enum member name (`MetricTagKey.With(enum)`, `_OTHER` for an undefined value) or a flag | `High` |
| No tag key may name personal data, free text, a clinical reading or an identifier | `carebridge.patient.name`, `carebridge.case.id` are rejected |

Meters are created through `IMeterFactory`, which the host owns and disposes, so a test can listen to one host's
meters without seeing another's.

**Why these rules.** Every distinct tag value set is a time series that the backend stores and bills. An id as a tag
creates one series per case and points at a person; free text can contain anything. Bounded enum tags keep the series
count fixed and the metrics free of PHI. The meter names are the names of the bounded contexts, so a v0.6 service and
the context that replaced it recorded the same instrument under the same meter, and dashboards and alerts survived the
cutovers.

### Catalog

| Instrument | Meter | Unit | Tags | Recorded by |
|---|---|---|---|---|
| `carebridge.cases.opened` | `CareBridge.CareManagement` | `{case}` | none | CareManagement, after a case opened at intake is committed (the v0.6 Case Service recorded it until it was deleted at the care-management cutover, #68) |
| `carebridge.cases.transitioned` | `CareBridge.CareManagement` | `{case}` | `carebridge.case.status` | CareManagement, after a case status change after intake is committed |
| `carebridge.milestones.transitioned` | `CareBridge.CareManagement` | `{milestone}` | `carebridge.milestone.status` | CareManagement, after a milestone change is committed: `Due` and `Missed` from the milestone scheduler, `Completed` and `Skipped` from coordinators |
| `carebridge.care_plans.completed` | `CareBridge.CareManagement` | `{care_plan}` | none | CareManagement, when a plan completes because its last milestone was resolved |
| `carebridge.observations.recorded` | `CareBridge.Monitoring` | `{observation}` | `carebridge.observation.source` | Monitoring, after recorded observations are committed (a replayed `Idempotency-Key` is not counted again) |
| `carebridge.rule_hits.recorded` | `CareBridge.Monitoring` | `{hit}` | `carebridge.rule.kind`, `carebridge.rule_hit.severity` | Monitoring, for each rule hit handed to the alert port |
| `carebridge.rule_hits.deduplicated` | `CareBridge.Monitoring` | `{hit}` | `carebridge.deduplication.outcome` | Monitoring, for rule hits that raised no alert (a repeat of an open alert, or a duplicate) |
| `carebridge.alerts.raised` | `CareBridge.Monitoring` | `{alert}` | `carebridge.alert.type`, `carebridge.alert.severity` | Monitoring, after raised alerts are committed: threshold, trend and missed-milestone alerts (the v0.6 Care-Gap Engine recorded it for its threshold rules until it was deleted at the monitoring cutover, #76) |
| `carebridge.alerts.transitioned` | `CareBridge.Monitoring` | `{alert}` | `carebridge.alert.action` | Monitoring, after an alert is acknowledged, resolved or escalated |
| `carebridge.tasks.sla_breached` | `CareBridge.Coordination` | `{task}` | `carebridge.task.priority` | Not yet: the coordination context sets SLA due dates ([#77](https://github.com/artemsemdev/CareBridge/issues/77)) but records no breach counter |

To add one, add the instrument to the context's meter class with `CreateCareBridgeCounter` (or the matching
`Meter.Create*` call with a validated name), add a row here, and add a test that listens with a `MeterListener` (see
`MonitoringMetricsTests` in `tests/Monitoring.Api.Tests`).

**Proof that the metrics leave the process.** `ServiceDefaultsMetricExportTests` builds a host with
`AddServiceDefaults()`, adds an in-memory exporter to the same `MeterProvider`, records on a `CareBridge.*` meter that
nothing registers explicitly, flushes, and asserts that the counter was exported with its meter, unit, value and tags.
It fails if the `AddMeter("CareBridge.*")` registration is removed. The OTLP exporter that feeds the dashboard reads the same provider.

---

## 5. PHI rules for telemetry

CareBridge processes synthetic data only, but the telemetry rules are written as if it were real (HIPAA minimum
necessary; [security-and-compliance.md](../architecture/security-and-compliance.md)).

| Allowed | Never |
|---|---|
| Ids (case, task, alert, observation, message, correlation id) in logs and span attributes | Patient name, date of birth, contact details, MRN, address |
| Enum values: observation type, severity, alert type, channel, status | Observation values and units of a reading |
| Counts, durations, sizes | Free text: titles, descriptions, notes, notification subject and body, recipients |
| Exception type on a span (`error.type`) | Message payloads, in a span attribute or a log line |
| The exception with its stack trace in a log record | Exception messages in span attributes or metric tags |
| | Client-supplied keys (`Idempotency-Key`) and tokens |
| | Ids as metric tags (section 4) |
| The trace id (`traceId`) in an error response | Exception messages, types or stack traces in an error response, in any environment |

Integration events carry no PHI either (the v0.6 `CaseCreated` carried the patient name, F10); the care-management
context's `CaseOpened` carries no patient identifier, and the contract tests' PHI guard checks every event.

---

## 6. Seeing it in the Aspire dashboard

Start everything with `aspire run` (see [local-development.md](local-development.md)) and open the dashboard link it
prints.

**One trace across services.** Record an out-of-range reading in the v2 SPA (the case page's observations tab, for
example SpO2 85 for a seeded case), or start the `device-simulator` resource, then open **Traces** and pick the trace
that starts at the `bff` request (`POST /api/monitoring/v1/observations`). It runs from the BFF to the `monitoring`
request, which stores the reading and stages the rule evaluation on the local queue `rule-evaluation`; Wolverine's spans
then show the evaluation handler raising the alert and the `send` spans relaying `ObservationRecorded` and `AlertRaised`
from the outbox to Service Bus ([the monitoring README](../../src/Contexts/Monitoring/README.md#evaluation-pipeline)).
The `coordination` and `notifications` handlers of `AlertRaised` continue the same trace: coordination creates the
follow-up task and relays `TaskCreated`, notifications writes the in-app notification and sends the e-mail to Mailpit.

A case is opened through the BFF (`POST /api/care-management/v1/cases`, from the v2 SPA's intake form): the trace runs
from the `bff` request to the `care-management` request, and Wolverine's `send` spans relay `CaseOpened`,
`CaseStatusChanged` and `CarePlanActivated` from the outbox to Service Bus. The `audit` and `insights` handlers of those
events continue the same trace.

Select a span to see its attributes; **Structured logs** filtered by the trace id shows every log line written in it.
For a v2 context, the request span is followed by Wolverine's `send` and the consumer's handler span (section 3).

The same data is available from the command line while the AppHost runs:

```bash
aspire otel traces bff --format Json -n 5                # traces with all their spans
aspire otel logs monitoring                              # structured logs
aspire export -o telemetry.zip                           # resources, console and structured logs, traces
```

**Custom metrics.** Open **Metrics**, pick the resource (`care-management` or `monitoring`) and the meter
(`CareBridge.CareManagement` or `CareBridge.Monitoring`). The counters appear after the first event is recorded and the
next export (Aspire sets `OTEL_METRIC_EXPORT_INTERVAL` to one second); the dimension filter shows the tag values
(severity, alert type, observation source). The dashboard's command-line API (`aspire otel`) covers logs,
spans and traces, not metrics, so metrics are checked in the **Metrics** page; the export tests above cover the
pipeline in CI.

---

## 7. Chaos strategies (tests only)

The service defaults carry Polly's chaos strategies (`Polly.Simmy`) for the resilience tests (#92,
[test strategy](../testing/test-strategy.md) row 15). They are injected into every outgoing `HttpClient` of a service
(innermost, so the standard resilience handler's retries and circuit breaker see the injected failures), and into the
BFF's proxy handler to the contexts.

| Key (`Chaos:*`) | Default | Meaning |
|---|---|---|
| `Enabled` | `false` | Turns the strategies on. **Only in the `Testing` and `Development` environments**: in any other environment the service refuses to start when it is `true`. |
| `LatencyInjectionRate`, `Latency` | `0`, `00:00:02` | The share of calls (0 to 1) delayed, and by how much |
| `FaultInjectionRate` | `0` | The share of calls that fail with a connection error (`HttpRequestException`) |
| `OutcomeInjectionRate`, `OutcomeStatusCode` | `0`, `503` | The share of calls answered with that status code, without reaching the server |

The rates are read on every call, so a test changes them while the host runs (reload its configuration). Nothing in the
AppHost, `appsettings*.json` or the Bicep sets `Chaos:*`; a service with chaos on logs a warning at start-up. The tests:
`tests/Resilience.Tests/ChaosGuardTests.cs` (the guard and the injection) and `tests/Bff.Tests/ContextResilienceTests.cs`
(the BFF's circuit breaker under injected latency and faults).
