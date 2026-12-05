# ADR-016: Messaging with Wolverine, Transactional Outbox/Inbox over Azure Service Bus

**Status:** Accepted
**Date:** 2026-12-02
**Deciders:** Solution architect
**Supersedes:** [ADR-004](004-azure-service-bus.md)
**Related:** [Rewrite plan](../v2/rewrite-plan.md) (F3, F4, F7, F8), [ADR-013](013-strangler-fig-rewrite.md), [#28](https://github.com/artemsemdev/CareBridge/issues/28), evidence: [messaging spike](https://github.com/artemsemdev/CareBridge/blob/6feed9bd14eb5b08ec0d1c00141635d9d5485d38/spikes/messaging/README.md)

## Context

The v2 bounded contexts communicate **only asynchronously**, through integration events (rewrite plan §3.1). The messaging layer therefore carries the platform's main consistency guarantee. In v0.6 that layer is a hand-rolled RabbitMQ client, and it has four defects:

- **F4: events are lost (dual write).** Every publishing endpoint commits to the database first, then publishes inside a `try/catch` that only logs a warning. Example: `src/services/case-service/CareBridge.CaseService/Program.cs`, lines 85–89 ("Failed to publish CaseCreated event … Case was still created."). A broker hiccup or a crash between the two steps silently drops the event. There is no outbox, and consumers have no inbox, so a redelivered message is processed again.
- **F3: poison messages loop forever.** `src/shared/CareBridge.Shared.Infrastructure/Eventing/EventConsumerBackgroundService.cs` (lines 79–82) reads an `x-retry-count` header that nothing ever writes, then `BasicNack(requeue: true)`. A failing message is redelivered immediately, forever. There is no back-off and no dead-letter queue. (Fixed for the v0.6 bus in #168: 3 attempts through a per-queue retry queue, then `<queue>.dlq`.)
- **F7: the publisher is fragile.** `RabbitMqEventPublisher.cs` blocks on async calls in its constructor (`CreateConnectionAsync().GetAwaiter().GetResult()`), shares one channel across concurrent requests, has no publisher confirms and never reconnects.
- **F8: traces break at every hop.** Only a custom `correlation-id` header is sent. W3C trace context is not propagated, so a trace ends at every asynchronous hop.

ADR-004 chose Azure Service Bus as the broker but said nothing about delivery guarantees in the application. The code then used RabbitMQ anyway. The rewrite needs a messaging approach that is proven before any context is built on it (ADR-013 "walking skeleton first"). Constraints:

- One maintainer, so no hand-maintained infrastructure code where a library does the job.
- Public portfolio repository: dependencies must be usable at zero cost under open-source licenses.
- The target stack is .NET 11, EF Core 11, PostgreSQL per context, Aspire for local orchestration, and Azure Container Apps (rewrite plan §3.2).
- MassTransit, the de facto default, has become commercial from v9, and v8 support ends on 2026-12-31.

A time-boxed spike ([`spikes/messaging`](https://github.com/artemsemdev/CareBridge/tree/6feed9bd14eb5b08ec0d1c00141635d9d5485d38/spikes/messaging), removed from the repository in v2.0.0; the link is pinned to the last commit that has it) tested the candidate against real PostgreSQL 18 and the Azure Service Bus emulator, with automated tests.

## Decision

### 1. Library: Wolverine (WolverineFx, MIT) with its EF Core transactional outbox and inbox

- **Outbox.** Integration events are staged in Wolverine's EF Core outbox. The envelope tables are mapped into each context's `DbContext` (`AddDbContextWithWolverineIntegration`). The business rows and the outgoing envelopes therefore commit in **one PostgreSQL transaction**. After the commit, Wolverine's sending agent relays the envelopes. If the broker is down or the process dies, the durability agent relays them later. No event is published for a rolled-back transaction.
- **Inbox.** Every listener uses the durable inbox (`UseDurableInboxOnAllListeners`). Incoming envelopes are stored with the message id as the primary key, and handled ids are kept (`KeepAfterMessageHandling`, default 24 h in our building block) to de-duplicate redeliveries. Handlers run under `AutoApplyTransactions`: the handler's `DbContext` changes, the inbox "handled" mark and any cascading outgoing messages commit in one transaction.
- **Durability mode.** `Balanced` in Azure (several replicas), `Solo` for local development and tests.
- **Scheduled messages** go through the same outbox (`ScheduleAsync`) and use Service Bus native scheduling (`ScheduledEnqueueTime`).

### 2. Transport: Azure Service Bus everywhere (emulator locally)

Service Bus is used **in Azure and locally**. Locally it is the Service Bus emulator, started by the Aspire AppHost (`AddAzureServiceBus(...).RunAsEmulator()`). There is no RabbitMQ in v2. The emulator works on Apple Silicon, but its SQL Server sidecar needs a workaround: Azure SQL Edge or Docker Desktop's Rosetta emulation (spike finding F-1). The AppHost and the test fixture apply the workaround automatically, so this did not change the transport decision.

**Topology convention:** one **topic per integration event type** (kebab-case of the type name, e.g. `intake-registered`) and one **subscription per consuming bounded context** (the context name, e.g. `care-management`). Topology is owned by infrastructure-as-code: the AppHost model locally (rendered into the emulator's `Config.json`) and Bicep in Azure. Wolverine's `AutoProvision()` and system queues stay **off**, so services need only the *Azure Service Bus Data Sender/Receiver* roles through managed identity. Because the topology is declared in two places (IaC and Wolverine routing), the M1 building block adds a test that checks they match.

### 3. Error policy

- Non-transient failures (`NonTransientMessageException`: validation or contract violations) are dead-lettered **immediately**.
- Any other exception gets an **exponential back-off** with `RetryWithCooldown` and is then dead-lettered. The building block implements **3 attempts in total** (200 ms, then 1 s; the acceptance criteria of #39), configurable per endpoint; the spike measured 4. Messages are never requeued forever (fixes F3).
- Because listeners are durable, dead letters land in the context's **`wolverine_dead_letters` table**, where they are queryable and replayable. The native Service Bus `$DeadLetterQueue` still receives broker-level failures, such as `MaxDeliveryCount` exceeded or TTL expiry. `EnableDeadLetterQueueRecovery()` drains those into the same table. Both are monitored.
- Retries never re-publish to the topic, because that would fan the copy out to every subscriber (spike finding F-6). Longer, durable back-off (minutes) uses a per-service retry queue declared in IaC.

### 4. The `IIntegrationEventPublisher` seam (limits lock-in)

Application code (endpoints, domain services) depends on two small interfaces in the building block. Neither exposes Wolverine types:

```csharp
public interface IIntegrationEventPublisher
{
    ValueTask PublishAsync<TEvent>(TEvent @event, CancellationToken ct = default) where TEvent : class, IIntegrationEvent;
    ValueTask ScheduleAsync<TEvent>(TEvent @event, DateTimeOffset deliverAt, CancellationToken ct = default) where TEvent : class, IIntegrationEvent;
}

public interface IUnitOfWork { Task CommitAsync(CancellationToken ct = default); }
```

One adapter implements both on top of `IDbContextOutbox<TDbContext>`. Wolverine-specific code is confined to the messaging building block (`AddIntegrationMessaging<TDbContext>()`) and to handler classes. Handlers are plain classes with a `Handle(TEvent, …)` method and can be ported mechanically. Integration events are plain C# records in contract assemblies. Their wire names are pinned with explicit versioned aliases (e.g. `intake.registered.v1`), and JSON Schema snapshots of them are contract-tested. Replacing Wolverine would mean rewriting one adapter, the bootstrap and the handler shells, not the domain or the endpoints.

### 5. Envelope and trace propagation

The envelope id is the Service Bus `MessageId` and the inbox de-duplication key. Wolverine also carries `conversation-id`, `source`, `sent-at` and the W3C **`traceparent` in the `parent-id` property**. The consumer's handler span continues the producer's trace (fixes F8). ServiceDefaults registers the `Wolverine` `ActivitySource` and `Meter` with OpenTelemetry, so traces span intake → Service Bus → consumer in the Aspire dashboard and Azure Monitor. Event payloads are PHI-minimized: identifiers and codes only.

### Evidence

The spike demonstrates all five required behaviors with automated tests against real infrastructure. All 8 tests pass ([results](https://github.com/artemsemdev/CareBridge/blob/6feed9bd14eb5b08ec0d1c00141635d9d5485d38/spikes/messaging/README.md#what-it-proves)):

1. Atomic save + publish, including rollback (no event) and broker outage (the event stays in the outbox and is relayed after recovery).
2. Inbox de-duplication (one message delivered 3 times, handled once).
3. Exponential retry, then dead-letter (4 attempts with 264/505/1003 ms gaps against 250/500/1000 ms configured).
4. A scheduled message (delivered after, never before, its due time).
5. W3C trace propagation (the consumer span is in the producer's trace, and `traceparent` is on the wire).

An Aspire.Hosting.Testing smoke test also runs the full AppHost end to end.

## Consequences

**Positive:**

- Fixes F3, F4, F7 and F8 with maintained library code instead of hand-rolled infrastructure. Connection management, reconnects, batching and sender circuit breakers come with the Service Bus transport.
- At-least-once delivery with idempotent consumption becomes the platform default, not a per-service discipline.
- Dead letters are data: queryable, replayable and alertable per context.
- One broker technology from laptop to Azure. The emulator is driven by the same AppHost model that describes the cloud topology.
- MIT-licensed, with no license-key or revenue-threshold risk for a public repository. The commercial pieces (CritterWatch, support contracts) are optional.

**Negative:**

- **Lock-in to Wolverine's runtime model** (code generation, handler conventions, envelope schema in every database). It is mitigated by the seam above, but the handler shells and the bootstrap would still need rewriting to migrate.
- **Smaller ecosystem and bus factor** than MassTransit/NServiceBus: Wolverine is largely driven by one company (JasperFx). It releases very often (6.67.0 and 7.0.0-rc.3 shipped in the same week), so Dependabot PRs need discipline.
- **Version skew with EF Core 11.** Wolverine 6.x is built against EF Core 10. Its Wolverine-managed EF migrations fail on EF Core 11 (spike finding F-3), although the outbox/inbox works. M1 uses EF Core migrations that exclude the Wolverine tables, or moves to Wolverine 7 (whose RC targets `net11.0`/EF Core 11) once it is GA.
- **Aspire version:** the spike ran on Aspire 13.6.5. ADR-015 sets Aspire 17.x for v2, so M1 (#39) re-runs the five spike behaviors on Aspire 17 and re-checks the emulator's SQL sidecar image on arm64.
- **Runtime code generation:** Wolverine 6 needs `WolverineFx.RuntimeCompilation` for dynamic codegen. Production builds should pre-generate handler code for fast cold starts on scale-to-zero Container Apps.
- **Local emulator cost:** about 1.8 GB of images, a SQL sidecar, 10–20 s to start, a scheduler that activates scheduled messages 1–5 s late, and an amd64-only SQL Server dependency on Apple Silicon (the workaround uses the retired Azure SQL Edge image, or Rosetta).
- Every context's database gets Wolverine's envelope tables, which must be included in migration, backup and cleanup thinking.

**Implementation (#39):** [messaging guide](../developer/messaging.md), [building block](../../src/BuildingBlocks/CareBridge.BuildingBlocks.Messaging/), [sample](../../tests/Messaging.Sample/) and [tests](../../tests/BuildingBlocks.Messaging.Tests/).

## Alternatives Considered

**MassTransit v8 (Apache 2.0):** This is the most widely used .NET bus. It has an EF Core outbox and inbox and first-class Service Bus support. However, v8 support ends on **2026-12-31**, a month after this decision, so a new codebase would start on an unsupported major version. Rejected.

**MassTransit v9 (commercial, Massient):** v9 and later require a paid annual license. Organizations under $1M in revenue may qualify for a 100% discount, but without commercial support. It is technically strong. It was rejected because it adds a license dependency and a revenue-threshold condition to a public portfolio project that others may fork, and because Wolverine covers the needed features under MIT. MediatR and AutoMapper have also moved to commercial licenses, so it is worth keeping the v2 core free of license-key dependencies.

**NServiceBus (Particular, commercial; source under RPL 1.5):** This is the most mature option, with excellent outbox semantics and tooling. It is free for development, but production is priced per logical endpoint. There is a small-business program, and the community tier is limited to 3 endpoints and 10,000 messages per day. The source license (RPL 1.5) is reciprocal. Rejected for licensing and cost, not capability.

**Rebus (MIT):** This is a lightweight, well-designed bus with Service Bus support and an optional commercial "Rebus Pro" add-on. It was not spiked. Wolverine provides everything this ADR needs in one MIT package: an outbox enlisted in the EF Core `DbContext` transaction on PostgreSQL, a durable inbox, scheduling, error policies and OpenTelemetry. Rebus has a smaller community, and its equivalent combination would have to be validated from scratch. A second spike would have offered no clear advantage, so Rebus was not pursued.

**Hand-rolled outbox/inbox on the Azure SDK:** This option has no dependency and is fully transparent. It was rejected because it means owning exactly the kind of code that failed in v0.6: relay polling, ordering, retries with back-off, scheduling, dead-letter handling, trace propagation and broker reconnects. It is weeks of work plus permanent maintenance for one developer. The `IIntegrationEventPublisher` seam keeps this option open as an exit path.

**Transport alternatives:**

- *RabbitMQ (locally, or self-hosted in Azure):* Wolverine supports it, and it is lighter locally (a single container on arm64). There is no managed RabbitMQ in Azure, so production would need either a stateful cluster on Container Apps/AKS or "RabbitMQ locally, Service Bus in the cloud" behind Wolverine's transport abstraction. The second option means testing against a broker with different semantics than production (dead-lettering, scheduling, sessions, size limits). The emulator works, so this was rejected in favor of Service Bus everywhere.
- *Wolverine's PostgreSQL transport:* It needs no broker at all and suits a single database. It loses broker-level fan-out, cross-database isolation (each context has its own database), Azure Monitor/KEDA integration and managed-identity access control. Rejected for inter-context messaging. It remains an option for intra-context background work.
- *Azure Event Grid / Event Hubs:* These were rejected in ADR-004 for workflow-style domain events. That reasoning still holds.

## References

- Spike: [`spikes/messaging/README.md`](https://github.com/artemsemdev/CareBridge/blob/6feed9bd14eb5b08ec0d1c00141635d9d5485d38/spikes/messaging/README.md) (tests, results, findings F-1…F-10; pinned to the last commit before the spike was removed)
- Rewrite plan: [`docs/v2/rewrite-plan.md`](../v2/rewrite-plan.md) §2 (F3, F4, F7, F8), §3.2, §6
- Wolverine: <https://wolverinefx.net> ("Released under the MIT License"); license file <https://github.com/JasperFx/wolverine/blob/main/LICENSE>; EF Core outbox/inbox <https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox.html>; NuGet `WolverineFx.AzureServiceBus` 6.67.0 (MIT) <https://www.nuget.org/packages/WolverineFx.AzureServiceBus>
- CritterWatch (optional commercial monitoring, free Community tier): <https://jasperfx.net/our-products/critterwatch/>
- MassTransit licensing and v8 end of support: <https://massient.com> ("MassTransit v9 and later require a MassTransit license", "Support for v8 ends December 31, 2026"); v8 repository license (Apache 2.0) <https://github.com/MassTransit/MassTransit>
- NServiceBus pricing and licensing: <https://particular.net/pricing>, source license (RPL 1.5) <https://github.com/Particular/NServiceBus/blob/master/LICENSE.md>, small-business program <https://particular.net/blog/launching-small-business-program>
- Rebus (MIT): <https://github.com/rebus-org/Rebus>
- Azure Service Bus emulator (development and test only; limitations and quotas): <https://learn.microsoft.com/azure/service-bus-messaging/overview-emulator>, <https://github.com/Azure/azure-service-bus-emulator-installer>
- MediatR/AutoMapper commercial licensing (context): <https://mediatr.io/>
- Aspire Service Bus integration: <https://learn.microsoft.com/dotnet/aspire/messaging/azure-service-bus-integration>
