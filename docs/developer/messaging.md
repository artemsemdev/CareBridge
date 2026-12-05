# Messaging

**Document type:** Developer guide
**Last updated:** 2026-12-05

This guide describes how a v2 bounded context publishes and consumes integration events: Wolverine 6 over Azure
Service Bus, a transactional outbox and a durable inbox in the context's own PostgreSQL database, retries with
exponential back-off, dead-lettering and scheduled delivery. It implements
[#39](https://github.com/artemsemdev/CareBridge/issues/39) and follows
[ADR-016](../decisions/016-messaging-wolverine-outbox.md) (Wolverine outbox), the
[event contract policy](../architecture/event-contract-policy.md) and [data-access.md](data-access.md).

---

## 1. The pieces

| Piece | Where | What it does |
|---|---|---|
| `CareBridge.BuildingBlocks.Messaging` | `src/BuildingBlocks/CareBridge.BuildingBlocks.Messaging/` | `AddCareBridgeMessaging<TDbContext>()`, the publishing seam (`IIntegrationEventPublisher`, `IUnitOfWork`), the topology convention, the error policy, the message store step for migrators and dead-letter monitoring |
| `CareBridge.Hosting` | `src/AppHost/CareBridge.Hosting/` | AppHost helpers: `AddCareBridgeServiceBus()`, `AddCareBridgeIntegrationEvent<TEvent>()`, `WithCareBridgeMessaging()` |
| Messaging sample | `tests/Messaging.Sample/` | A test-only producer and consumer context, each with its DbContext, migrator and API, plus an AppHost (section 11) |
| Tests | `tests/BuildingBlocks.Messaging.Tests/` | Outbox, inbox, error policy, scheduling, tracing, wire format, topology and an AppHost end-to-end test |

Versions: WolverineFx 6.67.0 (MIT, the latest stable release; 7.0 is still a release candidate). The packages are
`WolverineFx`, `WolverineFx.AzureServiceBus`, `WolverineFx.EntityFrameworkCore` and `WolverineFx.Postgresql`;
plus `WolverineFx.RuntimeCompilation` in every API host while handler code is generated at start-up (section 10).

## 2. Registering a context

A context's API registers its DbContext and messaging in one call:

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddCareBridgeMessaging<MonitoringDbContext>("monitoring", "monitoring-db", messaging => messaging
    .Publish<AlertRaised>()        // from Monitoring.Contracts
    .Subscribe<CaseOpened>());     // from CareManagement.Contracts
```

`AddCareBridgeMessaging` calls `AddCareBridgeDbContext<TDbContext>(...)` itself, so do not call it again. It turns off
EF Core's retrying execution strategy for that context: Wolverine's transactional middleware opens an explicit
transaction, which a retrying strategy refuses. Transient database failures in handlers are retried by the error policy
instead (section 7).

The context maps Wolverine's envelope tables in `OnModelCreating`, **before** the CareBridge conventions:

```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    // ... the context's own entities
    modelBuilder.MapCareBridgeMessageStorage();   // schema "wolverine"
    modelBuilder.ApplyCareBridgeConventions();
}
```

The migrator adds the message store step after the EF Core migrations:

```csharp
builder.AddServiceDefaults();
builder.AddCareBridgeDbContext<MonitoringDbContext>("monitoring-db");
builder.AddMigrationWorker<MonitoringDbContext>()
    .AddMessageStore();
return await builder.Build().RunMigrationWorkerAsync();
```

And the AppHost connects the API to Service Bus and declares the topology (section 5):

```csharp
var serviceBus = builder.AddCareBridgeServiceBus(useAzureSqlEdge: options.UseAzureSqlEdge);
serviceBus.AddCareBridgeIntegrationEvent<CaseOpened>("monitoring", "coordination");

builder.AddCareBridgeContext("monitoring", apiProjectPath: "...", migratorProjectPath: "...")
    .WithCareBridgeMessaging(serviceBus);
```

## 3. Publishing

Endpoints and application services depend on two interfaces from the Messaging block. Neither exposes a Wolverine
type, and the Domain project never references them; the endpoint or application service maps domain events to
integration events.

```csharp
app.MapPost("/alerts", async (RaiseAlert request, MonitoringDbContext db, IIntegrationEventPublisher events,
    IUnitOfWork unitOfWork, TimeProvider clock, CancellationToken cancellationToken) =>
{
    var alert = Alert.Raise(request, clock.GetUtcNow());
    db.Alerts.Add(alert);

    await events.PublishAsync(new AlertRaised(alert.Id, alert.Severity), cancellationToken);
    await events.ScheduleAsync(new AlertEscalationDue(alert.Id), alert.EscalateAt, cancellationToken);

    await unitOfWork.CommitAsync(cancellationToken);   // one transaction: the alert row and both outbox rows
    return Results.Created($"/alerts/{alert.Id}", alert.ToResponse());
});
```

- `PublishAsync` and `ScheduleAsync` stage the event in Wolverine's outbox (`IDbContextOutbox<TDbContext>`). Nothing is
  sent yet.
- `CommitAsync` saves the context's changes and the outbox rows in one database transaction, then hands the envelopes
  to the sender. If the transaction fails, for example on a unique index, nothing is published. If the broker is down
  or the process dies after the commit, the envelopes stay in `wolverine.wolverine_outgoing_envelopes` and the durability
  agent sends them later. The request does not wait for the broker.
- Delivery is at least once. Consumers de-duplicate by message id (section 6).

## 4. Handling

Handlers are Wolverine message handlers in the context's API assembly (or the one given to `DiscoverHandlersIn`):

```csharp
public static class CaseOpenedHandler
{
    public static void Handle(CaseOpened message, MonitoringDbContext db, TimeProvider clock)
    {
        db.Watches.Add(Watch.Start(message.CaseId, clock.GetUtcNow()));
    }
}
```

Because the handler takes the DbContext, Wolverine wraps it in a transaction (`AutoApplyTransactions`): the handler's
changes and the inbox row that marks the message handled are saved together. Throw `NonTransientMessageException` for
a message that can never succeed (section 7). A handler may publish follow-up events by returning them (for example as
`OutgoingMessages`) or through `IMessageBus`; they go through the same outbox, in the handler's transaction. Such
cascaded events do not pass through `IIntegrationEventPublisher`, so `AddCareBridgeMessaging` stamps the CloudEvents
properties (section 9) on every envelope sent to a published event's topic (`CustomizeOutgoing`); an event published
either way looks the same on the wire. Care-management's `TaskCompletedHandler` is an example: it completes a milestone
and returns `milestone-completed` (#65).

## 5. Topology

| Entity | Name | Example |
|---|---|---|
| Topic | One per event type and version: the versioned message type name `<type>.v<version>` | `carebridge.care-management.case-opened.v1` |
| Subscription | One per consuming context on each topic it consumes, named after the context | `monitoring` |

`MessagingTopology.TopicFor<TEvent>()` and `MessagingTopology.SubscriptionFor(context)` compute the names. One
subscriber is not a context: the BFF reads its own subscription `bff` on the alert, task and notification topics to push
live updates to the browser, with a plain Service Bus processor and no inbox, because a lost push is repaired by the
client ([ADR-020](../decisions/020-live-updates-signalr-in-the-bff.md), [BFF README](../../src/Bff/CareBridge.Bff/README.md#live-updates)). A breaking
change is a new version and so a new topic; consumers subscribe to the new topic while the old one drains.

The topology is declared in infrastructure as code, never by the services. Locally the AppHost declares it with
`AddCareBridgeIntegrationEvent<TEvent>(consumingContexts...)`, which Aspire renders into the emulator's configuration;
in Azure the same topology goes into Bicep. The services run with:

- no `AutoProvision()` and no `AddResourceSetupOnStartup()`, so they need only the Data Sender and Data Receiver roles;
- no Wolverine system queues (`SystemQueuesAreEnabled(false)`): no response, retry or control queues to declare.

Without the retry queue, a `Requeue()` or a native scheduled retry from a subscription would re-publish the copy to the
topic and so to every subscriber (spike finding F-6). Wolverine logs one warning per subscription listener at start-up
to say so. The error policy never requeues, so the warning is expected. `AssertSubscriptionRequeuesDoNotFanOut()` is
not used: in Wolverine 6.67 it refuses every subscription listener without system queues, whatever the error policy.

`TopologyTests` checks that the topics and subscriptions the sample AppHost declares are exactly the ones the contexts
publish to and listen on (ADR-016 risk 6), and `RuntimeTopologyTests` checks the same against Wolverine's routes and
listeners in the running services.

Aspire resource names allow only letters, digits and hyphens, so the helper names the topic resource after the topic
without `carebridge.` and with hyphens (`care-management-case-opened-v1`), and each subscription resource
`<topic resource>-<context>`. The Service Bus entity names are the real topic and subscription names.

## 6. Storage, outbox and inbox

Wolverine keeps its tables in the context's own database, in the `wolverine` schema: the outbox
(`wolverine_outgoing_envelopes`), the inbox and scheduled messages (`wolverine_incoming_envelopes`), dead letters
(`wolverine_dead_letters`) and its node and lock tables.

**Who creates them.** The migrator, never the API:

1. `MapCareBridgeMessageStorage()` maps the outbox and inbox tables into the DbContext model, which the EF Core outbox
   needs. It excludes them from the CareBridge conventions (no audit columns, no `xmin` token) and from EF Core
   migrations (`ExcludeFromMigrations`), so `dotnet ef migrations add` never generates them. The model snapshot shows
   them with `t.ExcludeFromMigrations()`.
2. `AddMessageStore()` registers a step that the migration worker runs after `Database.MigrateAsync()` and before the
   seeders. It builds a Wolverine host that is never started, points its PostgreSQL message store at the context's
   database and calls `IMessageStore.Admin.MigrateAsync()`. Wolverine creates or updates its own tables; a second run
   changes nothing. The step shows up as a `migrate-step <Context>` span.
3. The API runs with `AutoBuildMessageStorageOnStartup = AutoCreate.None`: it never changes the schema at run time.

Wolverine-managed EF Core migrations are not used: Wolverine 6 is built against EF Core 10 and they fail on EF Core 11
(spike finding F-3). The EF Core outbox and inbox themselves work on EF Core 11.

**Migration bundles.** An EF Core bundle (`scripts/build-migration-bundles.sh`) applies only the EF Core migrations, so
it does not create the Wolverine tables. In Azure the migration job must therefore run the context's migrator image
(the migration worker) rather than the bare bundle, or run the Wolverine step as well. #59 settles it: the migration
jobs run the migrator images ([deploy workflow](../deployment/ci-cd.md#deploy-workflow)).

**Inbox.** Every listener uses the durable inbox, keyed by the message id alone (`MessageIdentity.IdOnly`). A message
is persisted before it is acknowledged; a redelivery with the same id is discarded. Handled ids are kept for
`Messaging:InboxRetention` (24 hours by default).

## 7. Error policy

| Failure | What happens |
|---|---|
| `NonTransientMessageException`, `JsonException`, `WolverineSerializationException`, `InvalidEnvelopeException`, `UnknownMessageTypeNameException` | Dead-lettered at once, no retry |
| A message type nobody handles in this context | Dead-lettered (`UnknownMessageBehavior.DeadLetterQueue`) |
| Any other exception | Retried in-process with `Messaging:RetryDelays` (default 200 ms, then 1 s: three attempts in all), then dead-lettered |

Retries never requeue and never re-publish to the topic. For back-off in minutes, a context needs a per-service retry
queue declared in IaC (ADR-016 §3); none needs it yet.

Where the dead letter goes: with the durable inbox, the broker message is already completed once it is persisted, so
Wolverine dead-letters into its own `wolverine_dead_letters` table. A message can still land in the native Service Bus
dead-letter sub-queue of a subscription if it fails before it is persisted, for example when `MaxDeliveryCount` is
exceeded or its time to live expires. Each context drains those sub-queues into the same table
(`EnableDeadLetterQueueRecovery()`, #92), over the transport's own client (no extra AMQP connection), so every dead
letter of a context is in one place and is replayed the same way.

**When the database is down** (#92, `tests/Resilience.Tests`): a request that needs it fails fast with `503`
problem+json and `Retry-After` (`ApiExceptionHandler` maps a transient `DbException` anywhere in the exception chain),
and nothing is committed. A message that arrives meanwhile cannot be stored in the inbox: Wolverine pauses the
listener until the database answers again and hands the message back to the broker. On Service Bus without system
queues that hand-back is a copy sent to the **topic** with the same `wolverine-envelope-id`, so every subscriber of the
topic receives it once more; each one's inbox, keyed by that envelope id, discards the copy if it already handled the
message. The outbox keeps what was committed before the outage and relays it once the broker and the database answer.
An envelope sent while the database was down cannot be deleted from the outbox afterwards. It stays there, already
delivered, until Wolverine relays it again at the next start, and the inboxes discard that copy too.

## 8. Dead letters

**Visibility.** Each context runs a dead-letter monitor that counts, every `Messaging:DeadLetterPollInterval`
(30 s by default):

- the rows in `wolverine_dead_letters`;
- the messages in the native dead-letter sub-queue of each subscription the context listens on (peeked, never received;
  capped at 1,000 each).

It publishes them in three ways, all visible in the Aspire dashboard:

| Signal | Name |
|---|---|
| Gauge | `carebridge.messaging.dead_letters` on the `CareBridge.Messaging` meter, tagged `carebridge.dead_letter.store` (`wolverine` or `servicebus`) and, for Service Bus, `messaging.destination.subscription.name` |
| Health check | `messaging-dead-letters`: `Degraded` while any dead letter exists, with the counts as data. A degraded readiness probe still answers HTTP 200, so dead letters never take a replica out of rotation. |
| Log | A warning each time the total grows, naming the context and both counts |

**Alerts in Azure** (#278). Two rules in `infra/azure/slo-alerts/`, severity 3, evaluated every 15 minutes, notify the
environment's action group with the [dead-letter replay runbook](../runbooks/dead-letter-replay.md) in their
description ([quality attributes](../architecture/05-quality-attributes.md#dead-letter-alerts)); the gauge is also
charted in the operations workbook:

| Rule | Reads | Fires when | Blind while |
|---|---|---|---|
| `cb-<env>-servicebus-dead-letters` (metric alert) | The broker: the namespace's `DeadletteredMessages`, per topic | A topic's subscription has a message in its native dead-letter sub-queue | A running context has drained the sub-queue into its table (the other rule takes over) |
| `cb-<env>-wolverine-dead-letters` (log alert) | The gauge above in `AppMetrics`, store `wolverine`, latest value per context | A context's table has a row | The context is scaled to zero or down (no gauge is exported; the alert resolves with the rows still there), or its database is down (the gauge repeats the last count) |

So a handler failure raises the log alert, and a message the broker dead-letters for a context that is not running
raises the metric alert. The `bff` subscriptions have no inbox and nothing drains them: their dead letters keep the
metric alert firing until they are deleted in the portal.

**Inspect, replay, purge.** With the dead-letter tool `carebridge-dead-letters` (`tools/DeadLetters`, #92), which
reads the context's database only and never prints a payload; the procedure is the
[dead-letter replay runbook](../runbooks/dead-letter-replay.md). A replay marks the rows replayable; the running
context's durability agent moves them back into its inbox and handles them for its own listener only, so no other
subscriber of the topic sees the message again. `DeadLetterAdmin` in the building block is the API behind the tool.

## 9. Wire format, scheduling and tracing

What a published event looks like on Service Bus (asserted by `WireFormatTests`):

| Service Bus field | Value |
|---|---|
| `MessageId` | The Wolverine envelope id, a GUID; the inbox de-duplication key |
| `Subject` | The versioned message type alias `<type>.v<version>`, never a CLR name. Wolverine's Service Bus mapper uses `Subject` for the message type. |
| `ContentType` | `application/json` |
| `CorrelationId` | The trace id |
| Body | The event serialized with `IntegrationEventJson.Options` (the contract wire format) |
| Application properties | `cloudEvents:specversion`, `cloudEvents:type`, `cloudEvents:source`, `cloudEvents:dataversion`, `cloudEvents:time`; Wolverine's `parent-id` (the W3C `traceparent`), `conversation-id`, `source`, `sent-at` |

The alias comes from a Wolverine naming strategy (`IntegrationEventMessageNaming`) that names every type with
`[IntegrationEvent]` by its `MessageTypeName`. `RegisterMessageType(type, alias)` alone only maps an incoming alias
to the type; outgoing envelopes kept the CLR name.

**Scheduling.** `ScheduleAsync(event, deliverAt)` commits the event now with a scheduled time; Service Bus enqueues it
at that time (`ScheduledEnqueueTime`). The emulator activates scheduled messages up to a few seconds late; delivery is
never early.

**Tracing.** Wolverine writes the publishing span's W3C `traceparent` into the `parent-id` property, and the consumer's
handler span continues that trace. ServiceDefaults registers Wolverine's `ActivitySource` and meter, so a trace runs
from the HTTP request through the outbox and Service Bus into the handler in the Aspire dashboard. The span tree, and
how it differs from the messaging conventions, is in [observability.md](observability.md#wolverine-over-azure-service-bus).
`CareManagement.Integration.Tests` checks it end to end: an intake's send spans are in the request's trace and its
messages carry that trace in `parent-id`, and a consumed event's cascaded `milestone-completed` carries the producer's.

## 10. Configuration and code generation

All settings live in the `Messaging` section (`Messaging__RetryDelays__0=00:00:00.250` as environment variables):

| Setting | Default | Meaning |
|---|---|---|
| `BrokerConnectionName` | `messaging` | `ConnectionStrings:{name}` of the Service Bus namespace; the AppHost resource name. A full connection string (the emulator) is used as is; a bare namespace (`https://<name>.servicebus.windows.net/` in Azure) signs in with the app's managed identity, with Data Sender and Data Receiver roles only ([Identity and access](../architecture/identity.md)) |
| `Schema` | `wolverine` | PostgreSQL schema of Wolverine's tables |
| `Durability` | `Balanced` | Durability agents spread over the replicas; `Solo` for a single node (the tests use it) |
| `RetryDelays` | `00:00:00.200`, `00:00:01` | Back-off before each retry of a transient failure; configured values replace the list |
| `InboxRetention` | 24 hours | How long handled message ids are kept |
| `DeadLetterPollInterval` | 30 seconds | How often dead letters are counted |
| `CodeGeneration` | `Dynamic` | Wolverine's `TypeLoadMode` |
| `BrokerTryTimeout`, `BrokerMaxRetries` | 60 s, 3 | The Service Bus client's per-operation timeout and retries |

**Code generation.** Wolverine generates the code that calls handlers. With `CodeGeneration = Dynamic` (the default)
it compiles that code at start-up, which needs `WolverineFx.RuntimeCompilation` in the API project, together with
direct references to `Microsoft.CodeAnalysis` and `Microsoft.CodeAnalysis.Scripting` that lift Roslyn to the version
EF Core 11 Design uses (`Directory.Packages.props`). Wolverine 6 refuses to start in `Dynamic` mode without it, even in
a context that only publishes. For fast cold starts on scale-to-zero Container Apps, production images should switch to
`Static` with code pre-generated at build time; that needs the JasperFx command line in `Program.cs` and is set up
with the first deployed context.

## 11. The messaging sample and the tests

`tests/Messaging.Sample/` is a test-only pair of contexts:

| Project | Role |
|---|---|
| `Messaging.Sample.Contracts` | `IntakeRegistered` and `IntakeFollowUpDue` (`carebridge.sample-producer.*`, version 1) |
| `Messaging.Sample.Producer` (+ `.Migrator`) | `POST /intakes`: saves an intake, publishes `IntakeRegistered`, optionally schedules `IntakeFollowUpDue`, commits; 409 on a duplicate reference |
| `Messaging.Sample.Consumer` (+ `.Migrator`) | Handles both events into `handled_events`; references starting with `poison-` fail transiently, `invalid-` non-transiently; `GET /handled/{intakeId}` |
| `Messaging.Sample.AppHost` | PostgreSQL, the Service Bus emulator with the topology, and both contexts, through the `CareBridge.Hosting` helpers |

`tests/BuildingBlocks.Messaging.Tests` runs the producer and consumer in-process against PostgreSQL 18 and the Service
Bus emulator in Testcontainers (both databases migrated by the real migration workers), and starts the sample AppHost
with Aspire.Hosting.Testing. Docker-dependent tests are `[IntegrationFact]`.

| Test | Proves |
|---|---|
| `OutboxTests.Commit_DeliversTheEventOnce_AndDrainsTheOutbox` | A committed transaction delivers once |
| `OutboxTests.Rollback_PublishesNothing` | A rolled-back transaction publishes nothing |
| `OutboxTests.BrokerDown_CommitSucceeds_AndTheEventIsDeliveredAfterRecovery` | With the broker cut off (a TCP proxy drops and refuses its connections), the commit succeeds and the event waits in the outbox; once the broker is back, the same process delivers it exactly once |
| `InboxTests.SameMessageIdDeliveredThreeTimes_IsHandledOnce` | The same message id delivered 3 times is handled once |
| `ErrorPolicyTests` | A poison message is attempted exactly 3 times with growing gaps, then dead-lettered, and never re-published; a non-transient failure is dead-lettered after 1 attempt; the health check turns `Degraded` |
| `SchedulingTests` | A scheduled event arrives at, not before, its time |
| `TracePropagationTests` | The handler runs in the trace of the request that published; the span tree from the request through the outbox to the handler |
| `WireFormatTests` | Alias, CloudEvents properties and body on the wire |
| `TopologyTests`, `RuntimeTopologyTests` | The AppHost topology matches the declarations and Wolverine's routes and listeners |
| `AppHostEndToEndTests` | The sample AppHost runs both contexts end to end |
| `ConfigurationTests` | Options, the storage mapping, the naming strategy and up-to-date migrations (no Docker) |

```bash
dotnet test tests/BuildingBlocks.Messaging.Tests                               # all
dotnet test tests/BuildingBlocks.Messaging.Tests --filter "Category!=Integration"  # no Docker
aspire run --project tests/Messaging.Sample/Messaging.Sample.AppHost            # the sample in the dashboard
```

On arm64 hosts the emulator's SQL store is Azure SQL Edge (data-access.md and local-development.md explain why).
