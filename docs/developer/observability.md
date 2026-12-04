# Observability

**Document type:** Developer guide
**Last updated:** 2026-12-02

This guide describes the telemetry a CareBridge process emits and the rules for adding to it: logs, metrics and traces
through OpenTelemetry, W3C trace context through messages, the `CareBridge.*` domain metrics, and what must never appear
in a log line, a span or a metric. It implements [#42](https://github.com/artemsemdev/CareBridge/issues/42) (fixes
finding F8 in the [rewrite plan](../v2/rewrite-plan.md)). The target production pipeline (Azure Monitor, Grafana,
alerts) is described in [docs/architecture/observability.md](../architecture/observability.md).

---

## 1. The pieces

| Piece | Where | What it does |
|---|---|---|
| `ConfigureOpenTelemetry()` | `src/ServiceDefaults/CareBridge.ServiceDefaults/` | Logs, metrics and traces, the resource, the OTLP exporter. Every v2 service and every v0.6 service calls it |
| `CareBridge.BuildingBlocks.Observability` | `src/BuildingBlocks/CareBridge.BuildingBlocks.Observability/` | Telemetry names (`CareBridge.*`), metric conventions and their checks (`MetricConventions`, `CreateCareBridgeMeter`, `CreateCareBridgeCounter`, `MetricTagKey`), trace context in message headers (`MessageTraceContext`), the `messaging.*` attribute names. Depends only on `OpenTelemetry.Api` |
| `RabbitMqTelemetry` | `src/shared/CareBridge.Shared.Infrastructure/Eventing/` | v0.6 only: producer and consumer spans of the legacy RabbitMQ event bus |
| `DomainMetrics` | `src/shared/CareBridge.Shared.Infrastructure/Telemetry/` | v0.6 only: the domain counters the legacy services record |

**Why a building block and not more ServiceDefaults.** ServiceDefaults is the host's wiring: exporters, instrumentation
packages, health checks. A bounded context's domain and handlers need only names and conventions, so those live in a
small library that depends on `OpenTelemetry.Api` and nothing else. A context references the block to create its meter
and its spans; it never references the SDK or an exporter. ServiceDefaults registers the block's wildcards
(`CareBridgeTelemetry.ActivitySourceWildcard` and `MeterWildcard`, both `CareBridge.*`), so a new meter or
`ActivitySource` named `CareBridge.<Area>` is exported without any change to the host.

---

## 2. Signals

`ConfigureOpenTelemetry()` (called by `AddServiceDefaults()` in v2, and by `AddCareBridgeDefaults()` in v0.6) sets up:

| Signal | Sources |
|---|---|
| **Logs** | Every `ILogger` category through the OpenTelemetry logging provider, with the formatted message and the scopes as attributes (for example the legacy `CorrelationId` scope). Each record carries the trace and span id of the span it was written in |
| **Metrics** | ASP.NET Core, `HttpClient`, .NET runtime, Wolverine, every `CareBridge.*` meter |
| **Traces** | ASP.NET Core server spans (health probes excluded), `HttpClient` client spans, Wolverine, every `CareBridge.*` source. The v0.6 services' `SqlClient` instrumentation records nothing since the coordination cutover (#83) deleted the last SQL-backed one |
| **Resource** | `service.name` from `OTEL_SERVICE_NAME` (the Aspire resource name; the application name when unset), `service.instance.id`, `deployment.environment.name` |

The OTLP exporter is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. The Aspire AppHost sets it for every project,
so all three signals go to the dashboard. Without it (unit tests, a plain `dotnet run`), nothing is exported and the
console logger still writes to standard output.

**Log levels** are set in `appsettings.json` under `Logging:LogLevel`, as in any ASP.NET Core application. Every service
uses `Default: Information`, `Microsoft.AspNetCore: Warning`, and the v0.6 services add
`Microsoft.EntityFrameworkCore: Warning`. Use `Logging:OpenTelemetry:LogLevel` to filter only what is exported.

**No Serilog.** The v0.6 services used Serilog, which replaces the logging providers, so the OpenTelemetry log exporter
never saw their logs. Serilog is gone from every project and from `Directory.Packages.props`. The v0.6 request log (`UseSerilogRequestLogging`) is replaced by the ASP.NET Core server spans and
the `http.server.request.duration` metric.

### Writing a log line

Use the source-generated `[LoggerMessage]` pattern. The analyzers CA1848 and CA1873 enforce it everywhere, including the
v0.6 code.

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

### v2: Wolverine over Azure Service Bus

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

### v0.6: RabbitMQ

The legacy event bus had only a correlation id, so traces stopped at every publish (F8). `RabbitMqTelemetry` now adds:

| Span | Kind | Name | Parent |
|---|---|---|---|
| Publish | `Producer` | `publish {exchange}:{routingKey}` | The current span (for example the HTTP request, or the handler that publishes) |
| Process | `Consumer` | `process {exchange}:{routingKey}:{queue}` | The publish span, from the message headers |

The publisher writes the publish span's context into the AMQP headers with `MessageTraceContext.Inject`. The consumer
reads it back with `MessageTraceContext.Extract`, which accepts the UTF-8 byte arrays RabbitMQ delivers, restores the
baggage and starts the consumer span with the producer as its parent. A message without trace context starts a new
trace, never a child of whatever span is current on the consumer's dispatch loop. A failed delivery sets the span status
to `Error` and `error.type` to the exception type.

Both spans carry the [messaging semantic conventions](https://opentelemetry.io/docs/specs/semconv/messaging/rabbitmq/):
`messaging.system` (`rabbitmq`), `messaging.operation.type` (`send` or `process`), `messaging.operation.name`,
`messaging.destination.name`, `messaging.rabbitmq.destination.routing_key`, `messaging.message.id`,
`messaging.message.conversation_id` (the legacy correlation id), `messaging.message.body.size`, `server.address` and
`server.port`; the consumer adds `messaging.consumer.group.name` (the queue) and
`messaging.rabbitmq.message.delivery_tag`.

RabbitMQ.Client 7 has its own instrumentation (`RabbitMQ.Client.Publisher` and `RabbitMQ.Client.Subscriber`). It stays
off because ServiceDefaults does not register those sources: the CareBridge spans name the destination per the
conventions and never record a payload, and the legacy bus disappears with the last cutover.

`RabbitMqTracePropagationTests` in `tests/BuildingBlocks.Observability.Tests` runs a legacy publisher and consumer
against RabbitMQ in a container and asserts that the consumer span's parent is the producer span.

#### Failures, retries and dead letters (v0.6)

The legacy consumer follows the v2 error policy of ADR-016: **three attempts in total, then the dead-letter queue**,
never an endless requeue and never a re-publish to the topic exchange (fixes F3,
[#168](https://github.com/artemsemdev/CareBridge/issues/168)). Each consumer declares two extra queues next to its own
(`EventBusTopology`):

| Queue | Bound to | Holds |
|---|---|---|
| `<queue>.retry` | the default exchange (`x-dead-letter-exchange: ""`, `x-dead-letter-routing-key: <queue>`) | Copies waiting for their next attempt |
| `<queue>.dlq` | `carebridge.events.dlx` (direct), routing key `<queue>` | Messages whose last attempt failed |

When a handler throws, the consumer publishes a copy of the message to `<queue>.retry` with `x-retry-count`
incremented and a per-message TTL of `EventConsumerOptions.RetryDelay` (one second by default), waits for the broker's
publisher confirm, and only then acknowledges the original. When the TTL expires, the broker dead-letters the copy
through the default exchange back to `<queue>`, behind the messages that arrived meanwhile, so one failing message never
blocks the others. After attempt `EventConsumerOptions.MaxAttempts` (3; the audit service uses 5) the copy goes to
`carebridge.events.dlx` instead and lands in `<queue>.dlq`.

The copy is the same message: same body, `message_id` and correlation id, and every application header, including
`traceparent`, `tracestate` and `baggage`. Every attempt is therefore a consumer span that is a child of the original
producer span, with the original destination in its name, and a dead letter replayed later still joins the trace. The
copy adds `x-original-exchange` and `x-original-routing-key` (a retry arrives through the default exchange, and the
routing key selects the handler); a dead letter adds `x-attempts` and `x-exception-type` (the type only, never the
exception message). The broker's `x-death` history is not copied.

Why a retry queue and not quorum queues with `x-delivery-limit`: the v0.6 queues are classic queues, and RabbitMQ refuses
to redeclare an existing queue with a different type or arguments. Converting them would break every broker that already
has them, while the retry queue leaves the main queue's declaration unchanged. It also gives a delay between attempts,
which a delivery limit does not.

Telemetry of the failure path, with ids, the queue and counts only (section 5):

| Signal | What |
|---|---|
| Log, `Warning` | `Handling {EventType} message {MessageId} from queue {Queue} failed on attempt {Attempt} of {MaxAttempts}`, with the exception |
| Log, `Information` | `Retrying {EventType} message {MessageId} from queue {Queue}: attempt {Attempt} of {MaxAttempts} in {RetryDelay}` |
| Log, `Error` | `Dead-lettered {EventType} message {MessageId} from queue {Queue} after {Attempts} attempts` |
| Metric | `carebridge.messaging.dead_lettered` (section 4) |
| Span | Each failed attempt has status `Error` and `error.type` |

The delivery is acknowledged only after the copy is confirmed, so a crash in between can deliver a message once more
than intended; the legacy handlers must tolerate a duplicate, as with any at-least-once delivery. If the copy cannot be
published, the delivery is requeued as it is and the same attempt runs again.

`RabbitMqDeadLetterTests` asserts, against RabbitMQ in a container, that a handler that always throws is attempted
exactly three times and the message then sits in `<queue>.dlq` with its id, body and trace context; that healthy
messages on the same queue are handled while a poison message waits in the retry queue; and that every attempt is a
child of the producer span. `RetryEnvelopeTests` covers the headers and copies without a broker.

To look at dead letters locally, open the `legacy-rabbitmq` management UI from the Aspire dashboard, then **Queues** →
`<service>.dlq` → **Get messages**. Moving a message back to its queue is a manual step there (Shovel or a re-publish
to the default exchange with the queue name as the routing key); the legacy bus has no replay tool.

### Using MessageTraceContext elsewhere

Any transport that carries headers can use the block directly:

```csharp
var headers = new Dictionary<string, object?>();
MessageTraceContext.Inject(Activity.Current?.Context ?? default, headers);   // producer

var parent = MessageTraceContext.Extract(headers);                            // consumer
using var span = source.StartActivity("process orders", ActivityKind.Consumer, parent.ActivityContext);
```

It uses `Propagators.DefaultTextMapPropagator`, which the OpenTelemetry SDK sets to trace context plus baggage. Without
the SDK (a host that never called `ConfigureOpenTelemetry()`), the default propagator does nothing.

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
count fixed and the metrics free of PHI. The meter names are the names of the v2 bounded contexts, so a v0.6 service and
the context that replaces it record the same instrument under the same meter, and dashboards and alerts survive the
cutover.

### Catalog

| Instrument | Meter | Unit | Tags | Recorded by |
|---|---|---|---|---|
| `carebridge.cases.opened` | `CareBridge.CareManagement` | `{case}` | none | CareManagement, after a case opened at intake is committed (the v0.6 Case Service recorded it until it was deleted at the care-management cutover, #68) |
| `carebridge.cases.transitioned` | `CareBridge.CareManagement` | `{case}` | `carebridge.case.status` | CareManagement, after a case status change after intake is committed |
| `carebridge.milestones.transitioned` | `CareBridge.CareManagement` | `{milestone}` | `carebridge.milestone.status` | CareManagement, after a milestone change is committed: `Due` and `Missed` from the milestone scheduler, `Completed` and `Skipped` from coordinators |
| `carebridge.care_plans.completed` | `CareBridge.CareManagement` | `{care_plan}` | none | CareManagement, when a plan completes because its last milestone was resolved |
| `carebridge.observations.ingested` | `CareBridge.Monitoring` | `{observation}` | `carebridge.observation.type` | Nothing since the monitoring cutover (#76): the v0.6 Observation Service recorded it, after the observation was saved. Monitoring counts recorded readings as `carebridge.observations.recorded` |
| `carebridge.observations.recorded` | `CareBridge.Monitoring` | `{observation}` | `carebridge.observation.source` | Monitoring, after recorded observations are committed (a replayed `Idempotency-Key` is not counted again) |
| `carebridge.rule_hits.recorded` | `CareBridge.Monitoring` | `{hit}` | `carebridge.rule.kind`, `carebridge.rule_hit.severity` | Monitoring, for each rule hit handed to the alert port |
| `carebridge.rule_hits.deduplicated` | `CareBridge.Monitoring` | `{hit}` | `carebridge.deduplication.outcome` | Monitoring, for rule hits that raised no alert (a repeat of an open alert, or a duplicate) |
| `carebridge.alerts.raised` | `CareBridge.Monitoring` | `{alert}` | `carebridge.alert.type`, `carebridge.alert.severity` | Monitoring, after raised alerts are committed: threshold, trend and missed-milestone alerts (the v0.6 Care-Gap Engine recorded it for its threshold rules until it was deleted at the monitoring cutover, #76) |
| `carebridge.alerts.transitioned` | `CareBridge.Monitoring` | `{alert}` | `carebridge.alert.action` | Monitoring, after an alert is acknowledged, resolved or escalated |
| `carebridge.messaging.dead_lettered` | `CareBridge.Messaging` | `{message}` | none | v0.6 event consumers, when a message is moved to its dead-letter queue after the last attempt (section 3) |
| `carebridge.tasks.sla_breached` | `CareBridge.Coordination` | `{task}` | `carebridge.task.priority` | Not yet: the coordination context sets SLA due dates ([#77](https://github.com/artemsemdev/CareBridge/issues/77)) but records no breach counter; the v0.6 tasks had no due date, and the Task Service was deleted at the coordination cutover ([#83](https://github.com/artemsemdev/CareBridge/issues/83)) |

To add one, add the instrument to the context's meter class with `CreateCareBridgeCounter` (or the matching
`Meter.Create*` call with a validated name), add a row here, and add a test that listens with a `MeterListener` (see
`DomainMetricsTests`).

**Proof that the metrics leave the process.** `DomainMetricsExportTests` builds a host the way a v0.6 service does
(`AddCareBridgeDefaults()`, so ServiceDefaults' `ConfigureOpenTelemetry()`), adds an in-memory exporter to the same
`MeterProvider`, records through the real `DomainMetrics`, flushes, and asserts that `carebridge.cases.opened` and
`carebridge.alerts.raised` were exported with their meter, unit, value and tags. `ServiceDefaultsMetricExportTests` does
the same for a v2 host (`AddServiceDefaults()`) and a meter that nothing registers explicitly. Both fail if the
`AddMeter("CareBridge.*")` registration is removed. The OTLP exporter that feeds the dashboard reads the same provider.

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
| The trace id (`traceId`) and correlation id in an error response | Exception messages, types or stack traces in a v0.6 error response, in any environment |

**v0.6 error responses.** The legacy `ExceptionHandlerMiddleware` used to return the exception message as the
ProblemDetails `detail` in Development, and the AppHost runs the legacy services in Development. Exception messages can
echo request data (EF Core and SqlClient include parameter values), so since
[#169](https://github.com/artemsemdev/CareBridge/issues/169) every environment gets the same RFC 9457 problem: the v0.6
status mapping (`ValidationException` 400, `KeyNotFoundException` 404, `InvalidOperationException` and EF Core's
`DbUpdateException` 409, anything else 500) with a fixed title and detail per status, `instance` (the path),
`correlationId` and `traceId` (the 32-hex-digit W3C trace id, or `HttpContext.TraceIdentifier` without a trace, as in
`CareBridge.BuildingBlocks.Api`). The exception, with its message and stack trace, goes only to the log record
(`Unhandled exception, answered with status {StatusCode}`), which carries the same trace id; search the dashboard's
**Structured logs** or **Traces** by it. `ExceptionHandlerMiddlewareTests` checks both environments.

The #42 audit removed these from the v0.6 code: the notification service logged recipient, subject and body; the
care-gap engine logged the observation value and the alert title; the observation service logged the client's
`Idempotency-Key`. They now log ids and enum values only. The care-gap engine and the observation service were deleted
at the monitoring cutover (#76), the notification service at the coordination cutover (#83).

The legacy `CaseCreated` event carried the patient name in its payload (F10, the v0.6 contract). The spans never
recorded payloads, so it did not reach the telemetry. Its publisher, the Case Service, was deleted at the
care-management cutover (#68); the care-management context's `CaseOpened` carries no patient identifier.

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

The legacy trace that started at `POST /api/cases/{id}/observations` on the legacy gateway (the observation service,
`ObservationReceived`, the care-gap engine's `AlertRaised`, then the task and notification services) is gone: the
observation service and the care-gap engine were deleted at the monitoring cutover (#76), and the gateway answers 404
for those paths. The legacy trace that started at a task (`PATCH http://localhost:5000/api/tasks/{id}`, then
`TaskCompleted` to audit and reporting) went at the coordination cutover (#83), which deleted the task, appointment and
notification services: no legacy service publishes to RabbitMQ any more, so no legacy trace crosses services. The legacy
consumer spans (`process carebridge.events:<event>:<queue>`, section 3) are still checked by
`RabbitMqTracePropagationTests`.

The legacy `POST /api/cases` trace through the case and care plan services is gone: both services were deleted at the
care-management cutover (#68), and the gateway answers 404 for `/api/cases`. A case is now opened through the BFF
(`POST /api/care-management/v1/cases`, from the v2 SPA's intake form): the trace runs from the `bff` request to the
`care-management` request, and Wolverine's `send` spans relay `CaseOpened`, `CaseStatusChanged` and `CarePlanActivated`
from the outbox to Service Bus. No context handles those events yet, so the trace has no handler spans.

Select a span to see its attributes; **Structured logs** filtered by the trace id shows every log line written in it.
For a v2 context, the request span is followed by Wolverine's `send` and the consumer's handler span (section 3).

The same data is available from the command line while the AppHost runs:

```bash
aspire otel traces legacy-gateway --format Json -n 5     # traces with all their spans
aspire otel logs monitoring                              # structured logs
aspire export -o telemetry.zip                           # resources, console and structured logs, traces
```

**Custom metrics.** Open **Metrics**, pick the resource (`care-management` or `monitoring`) and the meter
(`CareBridge.CareManagement` or `CareBridge.Monitoring`). The counters appear after the first event is recorded and the
next export (Aspire sets `OTEL_METRIC_EXPORT_INTERVAL` to one second); the dimension filter shows the tag values
(severity, alert type, observation source). The dashboard's command-line API (`aspire otel`) covers logs,
spans and traces, not metrics, so metrics are checked in the **Metrics** page; the export tests above cover the
pipeline in CI.
