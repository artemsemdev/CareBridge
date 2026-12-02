# Messaging spike: Wolverine + EF Core outbox/inbox + Azure Service Bus

Time-boxed spike for [#28](https://github.com/artemsemdev/CareBridge/issues/28). It is the evidence for
[ADR-016](../../docs/decisions/016-messaging-wolverine-outbox.md).

The spike is **throwaway code**. It is self-contained (own `global.json`, solution and
`Directory.Packages.props`) and is **not** part of `CareBridge.slnx`. Milestone M1 issue #39 rebuilds it
as the messaging building block.

## What it proves

| # | Behavior | Test | Result |
|---|---|---|---|
| 1a | Atomic save + publish: a committed intake produces exactly one event, and the outbox drains | `AtomicPublishTests.Register_Committed_EventDeliveredOnceAndOutboxDrained` | ✅ pass |
| 1b | Atomic save + publish: a rolled-back transaction (unique-index violation, HTTP 409) publishes nothing | `AtomicPublishTests.Register_TransactionRolledBack_NoEventPublished` | ✅ pass |
| 1c | Broker outage: the intake commits while Service Bus is unreachable, the envelope stays in the outbox, and a restarted instance relays it once the broker is reachable | `AtomicPublishTests.Register_BrokerUnavailable_EventKeptInOutboxAndRelayedAfterRecovery` | ✅ pass |
| 2 | Inbox de-duplication: the same Service Bus message (same `MessageId`, byte-identical) delivered 3 times is handled once | `InboxDeduplicationTests.SameMessageIdDeliveredThreeTimes_HandlerRunsOnce` | ✅ pass |
| 3 | Exponential retry, then dead-letter: a poison message is tried 4 times with 250/500/1000 ms back-off, then dead-lettered. Nothing retries after that | `RetryAndDeadLetterTests.PoisonMessage_RetriedWithBackoff_ThenDeadLettered` | ✅ pass |
| 4 | Scheduled message: a follow-up scheduled 5 s ahead through the outbox is delivered no earlier than its due time | `ScheduledMessageTests.FollowUpScheduledFiveSecondsAhead_DeliveredAtDueTime` | ✅ pass |
| 5 | W3C trace propagation: the consumer's handler span and `Activity.Current` are in the producer's trace, and the context travels on the wire | `TracePropagationTests.ConsumerSpan_HasProducerTraceId` | ✅ pass |
| + | Aspire smoke test: the AppHost starts PostgreSQL, the Service Bus emulator (topology from the AppHost model) and both services, and an intake flows end to end | `AppHostEndToEndTests.AppHost_RegisterIntake_ConsumerHandlesEvent` | ✅ pass |

All tests run against **real infrastructure**: PostgreSQL 18 and the Azure Service Bus emulator 2.0.1
(Testcontainers), with the real intake and consumer apps running on Kestrel. Nothing is mocked or
stubbed. The last test runs the whole Aspire AppHost through `Aspire.Hosting.Testing`.

### Results (2026-12-02, Apple Silicon (arm64), Docker Engine 29.9.3, .NET SDK 11.0.100)

`dotnet test --project tests/MessagingSpike.Tests`:

```text
passed AppHostEndToEndTests.AppHost_RegisterIntake_ConsumerHandlesEvent (53s 534ms)
passed TracePropagationTests.ConsumerSpan_HasProducerTraceId (2s 535ms)
passed ScheduledMessageTests.FollowUpScheduledFiveSecondsAhead_DeliveredAtDueTime (6s 413ms)
passed InboxDeduplicationTests.SameMessageIdDeliveredThreeTimes_HandlerRunsOnce (5s 644ms)
passed RetryAndDeadLetterTests.PoisonMessage_RetriedWithBackoff_ThenDeadLettered (5s 301ms)
passed AtomicPublishTests.Register_BrokerUnavailable_EventKeptInOutboxAndRelayedAfterRecovery (8s 820ms)
passed AtomicPublishTests.Register_Committed_EventDeliveredOnceAndOutboxDrained (414ms)
passed AtomicPublishTests.Register_TransactionRolledBack_NoEventPublished (3s 453ms)
Test run summary: Passed!
  total: 8
  failed: 0
  succeeded: 8
  skipped: 0
  duration: 1m 44s 185ms
```

Selected test output (`ITestOutputHelper`) from the same run:

```text
Second POST for ref-b3ec924a1f5647b6b1fc returned 409; consumer saw exactly one IntakeRegistered for it.
Broker unreachable: intake 01a2346f-0c4f-… committed, 1 envelope(s) waiting in the outbox.
After recovery the outbox relayed the event; consumer handled it at 2026-12-02T01:47:11.2638060+00:00.
Wire message: MessageId=08df5016-22ea-…; properties: conversation-id=08df5016-22ea-…,
  parent-id=00-c7bbc93a75116193c27d79fdced4af0a-7215d932dd45204e-03, source=intake, sent-at=…,
  accepted-content-types=application/json, wolverine-protocol-version=1.0
Delivered 3x, handled 1x; inbox holds 1 row for envelope 08df5016-22ea-8ab0-0200-0000c36e0000.
Attempts: 4; gaps (ms): 264, 505, 1003; configured back-off: 250, 500, 1000
wolverine_dead_letters rows for this intake: 1; native Service Bus DLQ messages on consumer subscription: 0
Registered 01:46:45.105, due 01:46:50.105, handled 01:46:51.343 (+1238 ms).
  Broker ScheduledEnqueueTime=01:46:50.105, EnqueuedTime=01:46:51.176
Carrier property: parent-id=00-3da65fff1402e436427a1e402a6eb91a-597e979e624e48ed-03
AppHost end-to-end: intake 01a2346e-7fff-… -> Service Bus emulator -> consumer (message 08df5016-1442-…).
```

The trace test also prints the span tree. The consumer's Wolverine span is in the same trace as the
test's root span and is parented to the intake's ASP.NET Core request span:

```text
[MessagingSpike.Tests]   Client   clinician registers intake  span=ff29…  parent=0000…
[System.Net.Http]        Client   POST                        span=5ad5…  parent=ff29…
[Microsoft.AspNetCore]   Server   POST /intakes               span=bfb7…  parent=5ad5…
[Npgsql]                 Client   postgresql (commit)         span=f8a6…  parent=bfb7…
[Wolverine]              Producer send                        span=e698…  parent=bfb7…
[Wolverine]              Internal MessagingSpike.Contracts.IntakeRegistered   span=7271…  parent=bfb7…   ← consumer
[Npgsql]                 Client   postgresql (inbox + handled_events)          parent=7271…
```

## Layout

```text
spikes/messaging/
├── global.json                 SDK 11.0.100 (rollForward latestFeature), Microsoft.Testing.Platform runner
├── Directory.Packages.props    central package versions
├── MessagingSpike.slnx
├── src/
│   ├── MessagingSpike.Contracts        integration events + IIntegrationEventPublisher / IUnitOfWork seam (no Wolverine types)
│   ├── MessagingSpike.Messaging        prototype of the M1 building block: AddIntegrationMessaging<TDbContext>(),
│   │                                   topology convention, error policy, Wolverine adapter for the seam
│   ├── MessagingSpike.ServiceDefaults  OpenTelemetry (incl. the "Wolverine" ActivitySource) + health
│   ├── MessagingSpike.Intake           Minimal API: POST /intakes saves an intake and publishes IntakeRegistered
│   │                                   (and optionally schedules IntakeFollowUpDue) in ONE transaction
│   ├── MessagingSpike.Consumer         Wolverine handlers behind a durable inbox; GET /handled/{intakeId}
│   └── MessagingSpike.AppHost          Aspire: PostgreSQL (db per context) + Service Bus emulator + both services
└── tests/MessagingSpike.Tests          xUnit v3 + Testcontainers + Aspire.Hosting.Testing
```

How it fits together:

```text
POST /intakes ──► IntakeDbContext.Add(intake)
                  IIntegrationEventPublisher.PublishAsync(IntakeRegistered)   ┐ staged in Wolverine's EF Core outbox
                  IIntegrationEventPublisher.ScheduleAsync(IntakeFollowUpDue)  ┘
                  IUnitOfWork.CommitAsync()  ── one PostgreSQL transaction: intake.intakes + wolverine.wolverine_outgoing_envelopes
                        │ after commit: sending agent → Service Bus topic "intake-registered" (traceparent in `parent-id` header)
                        ▼
      Service Bus topic per event ── subscription per consuming context ("consumer")
                        ▼
      consumer: durable inbox (wolverine_incoming_envelopes, PK = message id) → handler → one transaction
                (consumer.handled_events + inbox row marked handled); failures → back-off → wolverine_dead_letters
```

## How to run

Prerequisites: .NET SDK 11.0.100 and Docker. No credentials are needed. Aspire generates the
PostgreSQL password (user secrets), the emulator uses its documented, well-known local key, and the
tests generate a throwaway SQL password for each run.

```bash
cd spikes/messaging
dotnet build MessagingSpike.slnx
dotnet test --project tests/MessagingSpike.Tests          # all 8 tests, ~2 min after the images are pulled
dotnet run --project src/MessagingSpike.AppHost           # Aspire dashboard: traces across intake → Service Bus → consumer
```

Try it against the running AppHost (ports are shown in the dashboard):

```bash
curl -X POST http://localhost:<intake-port>/intakes -H 'content-type: application/json' \
     -d '{"reference":"demo-001","followUpAfterSeconds":10}'
curl http://localhost:<consumer-port>/handled/<intake-id>
```

On Apple Silicon the emulator's SQL dependency is switched automatically (see finding F-1). To use the
default SQL Server image anyway (for example with Docker Desktop's Rosetta emulation enabled), set
`SPIKE_EMULATOR_SQL_IMAGE=mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04` for the tests, or
`Spike__KeepEmulatorSqlImage=true` for the AppHost.

## Versions (verified on nuget.org, 2026-12-02)

| Component | Version | Notes |
|---|---|---|
| .NET SDK / runtime | 11.0.100 / net11.0 | |
| WolverineFx (+ `.EntityFrameworkCore`, `.Postgresql`, `.AzureServiceBus`, `.RuntimeCompilation`) | 6.67.0 | MIT. Latest stable. 7.0.0-rc.3 shipped 2026-12-01 with a `net11.0` / EF Core 11 build |
| EF Core / Npgsql EF provider | 11.0.0 / 11.0.0 | |
| Aspire (`Aspire.Hosting.*`, `Aspire.AppHost.Sdk`) | 13.6.5 | The brief asked for the latest 13.x. **Aspire 17.0.0 (stable, 2026-11-18, net10/net11) also exists**; ADR-015 should decide |
| Azure.Messaging.ServiceBus | 7.21.0 | |
| Service Bus emulator image | 2.0.1 | Multi-arch (amd64 + arm64) |
| PostgreSQL image | 18-alpine | |
| xUnit v3 / Testcontainers / Shouldly | 4.0.3 / 4.17.0 / 4.3.0 | |
| OpenTelemetry | 1.21.0 | |

## Findings

**F-1: the Service Bus emulator *does* run on Apple Silicon, but its SQL Server dependency does not (by default).**
The emulator image 2.0.1 is multi-arch, but it stores its state in SQL Server. Both Testcontainers and
Aspire 13.6.5 start `mcr.microsoft.com/mssql/server:2022-*`, which is amd64-only. On this machine,
Docker Desktop's amd64 emulation runs through QEMU (`UseVirtualizationFrameworkRosetta: false`), and
SQL Server crashes on start (`qemu: uncaught target signal 11 (Segmentation fault)`). The emulator then
never becomes ready. **Workaround in the spike:** on arm64, use `mcr.microsoft.com/azure-sql-edge`,
which has a native arm64 image. The emulator started in about 10 s and every test passed.
- Tests: `MessagingFixture` wires a SQL Edge `MsSqlContainer` into the emulator with `WithMsSqlContainer(...)`.
- Aspire: `AppHost.cs` swaps the image of the `messaging-mssql` sidecar in a `BeforeStartEvent` handler.

Caveat: Azure SQL Edge was retired in September 2025 and gets no fixes. That is acceptable for a
local, throwaway emulator store, but it is not a long-term answer. The alternatives are enabling
Rosetta in Docker Desktop (Settings → General → "Use Rosetta for x86_64/amd64 emulation") or waiting
for an arm64 SQL dependency from Microsoft. CI runs on x64 Linux and is not affected. **Implication for
the decision:** none. Service Bus can be used everywhere, including locally, so the RabbitMQ /
PostgreSQL-transport fallback was not needed.

**F-2: the emulator's scheduler is coarse.** The scheduled message carried the right
`ScheduledEnqueueTime` (the broker scheduled it natively), but the emulator activated it 1–5 s after its
due time, depending on the run (once due `…40.718` / enqueued `…45.705`, once due `…50.105` / enqueued
`…51.176`). Delivery is never *early*, which is the contract.
Lateness depends on the broker, so tests must assert "not before due + generous upper bound", never
exact timing.

**F-3: Wolverine 6.67 + EF Core 11 incompatibility in Wolverine-managed EF migrations.**
`UseEntityFrameworkCoreWolverineManagedMigrations()` (via Weasel.EntityFrameworkCore, built against
EF Core 10) fails at startup with
`MissingMethodException: IIndex.get_Properties()`. The outbox/inbox itself (envelope mapping,
`IDbContextOutbox<T>`, transactional middleware) works on EF Core 11. The spike creates business tables
with idempotent DDL instead. For M1, either use EF Core migrations with the Wolverine tables excluded,
or move to Wolverine 7 (RC with a `net11.0` / EF Core 11 build) once it is GA.

**F-4: no runtime provisioning.** `AddResourceSetupOnStartup()` also provisions broker objects through
the Service Bus administration API. That failed here because the administration client was pointed at
the emulator's AMQP endpoint (`HttpIOException: The response ended prematurely`). Wolverine does have
`UseAzureServiceBusEmulator(connection, managementConnection)` for the emulator's separate management
port (5300), but we deliberately do not provision at runtime. Topology belongs in infrastructure-as-code:
the AppHost model (rendered into the emulator's `Config.json`) locally, and Bicep in Azure. With that,
services need only *Data Sender/Receiver* roles. Wolverine's `AutoProvision()` stays off.

**F-5: where dead letters go depends on the listener mode.** With a **durable inbox**, Wolverine
completes the Service Bus message once it is persisted in `wolverine_incoming_envelopes`. Failures after
that are dead-lettered into **`wolverine.wolverine_dead_letters`** (PostgreSQL), not the native
`$DeadLetterQueue` (the test shows 1 row there and 0 native DLQ messages). That is a good thing: dead
letters are queryable and replayable (`IDeadLetters`, SQL, CritterWatch). The native DLQ still
catches broker-level failures, such as `MaxDeliveryCount` exceeded before persistence or TTL expiry.
`EnableDeadLetterQueueRecovery()` can drain those into the same table. So there are two places to
monitor, and M1 should alert on both.

**F-6: "retry" must not mean "re-publish to the topic".** Wolverine warns that with system queues
disabled, a `Requeue()` or *native scheduled retry* from a **subscription** re-publishes the copy to the
**topic**, which fans it out to *every* subscriber. The spike's policy uses in-process
`RetryWithCooldown` (no requeue), so it is safe. For durable, longer back-off (minutes) M1 must either
enable a per-service retry queue (`SystemQueuesAreEnabled(true)` plus that queue in Bicep) or use
`ScheduleRetry` against the durable inbox. `AssertSubscriptionRequeuesDoNotFanOut()` can enforce this.

**F-7: trace propagation works out of the box, with one nuance.** Wolverine writes the W3C
`traceparent` into the `parent-id` application property. The consumer's handler span (named after the
message type, kind `Internal`) is parented to the **producer's span that was current at publish time**
(the ASP.NET Core request span). It is not parented to Wolverine's `send` span, because the outbox sends
after the commit. The trace is continuous in the Aspire dashboard. There is no separate
`Consumer`-kind "receive" span.

**F-8: Wolverine 6 no longer bundles Roslyn.** Dynamic handler code generation needs
`WolverineFx.RuntimeCompilation`. Otherwise startup fails with
`no IAssemblyGenerator (Roslyn) is registered`. For M1, pre-generate handler code
(`dotnet run -- codegen write`, `TypeLoadMode.Static`) for faster cold starts on Container Apps
scale-to-zero, and keep runtime compilation for development only.

**F-9: message identity.** Wolverine's envelope id becomes the Service Bus `MessageId`, and inbox
de-duplication is keyed on it (`MessageIdentity = IdOnly`). That is right for database-per-context.
A modular monolith that shares one inbox between contexts would need `IdAndDestination`. Topic
duplicate detection (`RequiresDuplicateDetection`) is deliberately off in the spike so the inbox is
what gets tested. In Azure it is a cheap first line of defense, but only within its time window.

**F-10: message type names.** By default the wire type is the CLR full name
(`MessagingSpike.Contracts.IntakeRegistered`). M1 should pin explicit, versioned aliases
(e.g. `intake.registered.v1`) so contracts can be moved and renamed without breaking consumers.

## Pain points

- Two "Wolverine-isms" leaked into handlers: `Envelope` injection (used here only for test assertions) and
  the static `Handle` convention. Both are optional. Business handlers can stay plain, and the publishing
  side only sees `IIntegrationEventPublisher` / `IUnitOfWork`.
- The emulator needs a SQL sidecar, ~1.8 GB of images on first pull, and ~10–20 s to start. That is
  fine for an assembly-level fixture, but too slow for per-test containers.
- The emulator's `Config.json` cannot change at runtime, so the topology has to be declared twice:
  in the AppHost (and later Bicep) and in Wolverine routing. The `Topology` naming convention keeps both
  in sync, and M1 should add a test that compares them.
- EF Core 11 is newer than what Wolverine 6 is compiled against (F-3).

## Effort to productize in M1 (#39, messaging building block)

| Work item | Estimate (ideal days) |
|---|---|
| `CareBridge.BuildingBlocks.Messaging`: `AddIntegrationMessaging<TDbContext>()`, `IIntegrationEventPublisher`/`IUnitOfWork` seam, topology convention, error policy, message aliases, static codegen | 1.0 |
| EF Core migrations with Wolverine tables excluded (or Wolverine 7 GA upgrade), schema per context | 0.5 |
| Managed-identity auth (`UseAzureServiceBus(ns, TokenCredential)`), Bicep topics/subscriptions + Data Sender/Receiver role assignments | 0.5 |
| Observability: OTel wiring, dead-letter metrics/alerts on both DLQ locations, replay runbook | 0.5 |
| Reusable test harness (this fixture → `CareBridge.Testing.Messaging`), CI on x64 with the SQL Server sidecar, contract snapshot of event schemas | 1.0 |
| **Total** | **≈ 3.5 days (size L)** |
