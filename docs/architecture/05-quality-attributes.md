# 05 · Quality Attributes

**Document type:** Architecture: quality attributes
**Status:** Living document, checked against the code of v2.0.0
**Last updated:** 2026-12-06

How CareBridge v2 states and checks its quality attributes. Each section is self-contained:

- [At a glance](#at-a-glance): each quality, the mechanism that provides it and what checks it.
- [Performance budgets](#performance-budgets): what k6 checks on every run of the performance tests
  ([#91](https://github.com/artemsemdev/CareBridge/issues/91)), on a CI runner; a regression gate.
- [Service level objectives](#service-level-objectives): the objectives of the demo in Azure
  ([#96](https://github.com/artemsemdev/CareBridge/issues/96)), with burn-rate alerts; they spend an error budget.
- [Trace waterfall](#trace-waterfall): one recorded trace of an abnormal reading through every context.

Two budgets (ingestion acknowledgment, the alert latency) keep the targets of the v0.6
[non-functional requirements](../archive/v0.6/product/non-functional-requirements.md), which are archived with the
v0.6 product documents; the others come from the issues named in the tables. The test layers and gates are in the
[test strategy](../testing/test-strategy.md) (layer 14, §4.3).

---

## At a glance

| Quality | How v2 provides it | What checks it |
|---|---|---|
| **Latency and throughput** | Ingestion stores and acknowledges without waiting for the rules (durable local queue); reads are indexed, cursor-paged and served from each context's own database or insights' read models | The k6 [performance budgets](#performance-budgets) (`performance.yml`, manual dispatch) |
| **Availability** | Contexts are independent processes; a failing context is cut off by the BFF's circuit breaker and the others keep serving; a stopped consumer delays only its own subscription ([04 · Runtime sequences §2](04-runtime-sequences.md#2-a-home-reading-to-the-dashboard)) | The [SLOs](#service-level-objectives) and their burn-rate alerts in the Azure templates; the AppHost smoke test |
| **Consistency** | Transactional outbox and durable inbox: an event is published if and only if its change is stored, and applied at most once by each consumer; idempotent handlers and unique indexes; insights' merges are order-independent ([03 · Components](03-components.md#outbox-inbox-and-local-queues)) | Integration tests per context (Testcontainers), the contract tests, the insights rebuild checksum |
| **Recoverability** | Retries, then `wolverine_dead_letters` with a monitor, a health check and alerts; replay by runbook; projections rebuilt from the event archive | [Dead-letter alerts](#dead-letter-alerts), [dead-letter replay](../runbooks/dead-letter-replay.md) |
| **Security and privacy** | The SPA holds no token; a token per context audience; permissions per endpoint; PHI-free events in pushes and notifications; synthetic data only ([ADR-010](../decisions/010-synthetic-data-only.md)) | [ASVS L2](../security/asvs-l2.md), the [threat model](../security/threat-model.md), the authorization matrix tests |
| **Auditability** | Every integration event and every case read is recorded in the append-only, hash-chained audit log | Chain verification ([audit log](audit-log.md)) |
| **Observability** | OpenTelemetry in every process, W3C trace context across HTTP and messages, a meter per context | The [trace waterfall](#trace-waterfall), the Aspire dashboard, the workbook ([observability](observability.md)) |
| **Modifiability** | Bounded contexts that share only their `*.Contracts`; vertical slices; a context template | `tests/Architecture.Tests`, the [event contract policy](event-contract-policy.md) and its snapshot tests |
| **Cost** | Context APIs scale to zero in the Azure templates; Burstable PostgreSQL; a budget and optional stop schedules | [Cost guardrails](../deployment/azure.md#cost-guardrails-97), [what the SLOs cost](#what-the-slos-cost) |

---

## Performance budgets

A budget is a number a run must meet, enforced as a k6 threshold in
[`tests/performance/budgets.js`](../../tests/performance/budgets.js): a missed budget fails the run (k6 exits with 99)
and the workflow. The scenarios, the load and how k6 authenticates are in
[tests/performance/README.md](../../tests/performance/README.md).

### The environment the budgets hold for

The budgets hold for **one shared GitHub-hosted runner** (`ubuntu-latest`: 4 vCPU, 16 GB RAM) that runs the whole
stack and the load generator at once:

- the Aspire AppHost in Release, with throwaway containers: PostgreSQL 18 (one server, one database per context and
  the BFF's), the Azure Service Bus emulator and its SQL Server, Keycloak and Mailpit;
- the six context APIs, the BFF and the Aspire dashboard, which receives every service's traces, metrics and logs over
  OTLP;
- k6, generating all scenarios from the same machine.

This is **not production hardware**, and the numbers are not a capacity statement for Azure: in Azure each context runs
in its own container app on a managed PostgreSQL server and a real Service Bus namespace (ADR-017), with none of them
competing for four cores. On the runner the budgets are **regression gates**: a change that makes a hot path slower,
adds a query to it or blocks a request on the broker shows up as a missed budget. The objectives of the deployed demo, which spend an error
budget, are the [service level objectives](#service-level-objectives).

The workflow is [`performance.yml`](../../.github/workflows/performance.yml): manual dispatch (for example before a
release) and pull requests that change the performance tests. Nothing runs on a schedule, and there is no deployed
`dev` environment to run against: CareBridge is a portfolio demo whose Azure templates are never deployed.

### Budgets

Measured over 3 minutes after a 30-second warm-up, with every scenario running at the same time. Latencies are k6's
`http_req_duration`: the whole request as the client sees it (through the BFF for the two screens), so they include the
BFF hop and are stricter than the services' own server time.

| Budget | k6 threshold | Scenario | Source |
|---|---|---|---|
| Observation batch ingestion: **200 observations/s sustained** | every batch the arrival rate asks for is sent (`dropped_iterations == 0`) and ≥ 99 % of 200/s × the duration is stored | `observation_ingestion`: 10 batches of 20 readings a second on monitoring's batch API, with the device client's token | #91 |
| Ingestion error rate **< 1 %** | `http_req_failed < 0.01` | `observation_ingestion` | #91 |
| Ingestion acknowledgment **p95 < 200 ms** | `p(95) < 200` | `observation_ingestion` | [NFRs](../archive/v0.6/product/non-functional-requirements.md) |
| Dashboard read **p95 < 300 ms** | `p(95) < 300` over the dashboard screen's four insights reads, errors < 1 % | `dashboard`: Omar, 2 views a second through the BFF | #91 |
| Case list **p95 < 200 ms** | `p(95) < 200`, errors < 1 % | `case_list`: Cora, 10 first pages a second through the BFF | #91 |
| Abnormal observation → alert raised **p95 < 30 s**, every probe alerts | `p(95) < 30000`, `alert_raised == 1`; and `min >= 0`, the probe's own check: a negative latency means it measured another alert (#286) | `alert_latency`: one abnormal reading every 10 s, during the load above, each probe waiting for its own alert | [NFRs](../archive/v0.6/product/non-functional-requirements.md), [ADR-014](../decisions/014-right-sized-service-decomposition.md) |

### Measured

Each run writes its numbers to the job summary and keeps them in the workflow's `performance-<run>` artifact (k6's
`summary.json`, 90 days), which is where the runner's trend lives.

**Runner** (`performance` workflow, GitHub-hosted `ubuntu-latest`, 4 vCPU and 16 GB, the whole AppHost and k6 on the
same machine; [run 47485744007](https://github.com/artemsemdev/CareBridge/actions/runs/47485744007), 2026-12-05, with the
#272 pool caps, the #280 insights fix and the corrected alert probe of
[#286](https://github.com/artemsemdev/CareBridge/issues/286)): every budget met.

| Budget | Measured on the runner | Budget |
|---|---|---|
| Observation batch ingestion | 36,000 observations in 180 s (200.0/s), 0 dropped iterations, 0.00 % errors | 200/s, < 1 % errors |
| Ingestion acknowledgment | p95 41 ms (median 7 ms, p99 85 ms) | p95 < 200 ms |
| Dashboard read (the screen's four insights reads) | p95 23 ms, 0.00 % errors | p95 < 300 ms |
| Case list (first page, 25 cases) | p95 13 ms, 0.00 % errors | p95 < 200 ms |
| Abnormal observation → its own alert raised | p95 62 ms (median 26 ms, 6 to 67 ms), 19 of 19 probes | p95 < 30 s |
| Abnormal observation → its alert on the insights timeline (reported, no budget) | 19 of 19 within 60 s: median 16.1 s, p95 46.2 s | — |

The runner's emulator (SQL Server 2022 on amd64) delivered every probe's `alert-raised` within the minute, where the
local runs below lost most of them to the emulator's throttling; the timeline latency is the broker's delivery, not
insights' projection. The emulator throttles far below the k6 event rate: see
[The Service Bus emulator's ceiling](#the-service-bus-emulators-ceiling) ([#287](https://github.com/artemsemdev/CareBridge/issues/287)).

**Local reference run** (2026-12-05, 3 minutes after the 30-second warm-up, every scenario at once): an Apple Silicon
laptop with Docker Desktop (8 GB VM) running the whole AppHost and k6. Faster than the runner, so it shows the headroom,
not the gate.

| Budget | Measured | Budget |
|---|---|---|
| Ingestion | 36,020 observations stored in 180 s (200.1/s), no dropped batch, 0 errors | 200/s, < 1 % errors |
| Ingestion acknowledgment | p95 18 ms (median 8 ms, p99 35 ms) | p95 < 200 ms |
| Dashboard read | p95 26 ms over the four reads (key figures p95 35 ms; the other three 17 ms) | p95 < 300 ms |
| Case list | p95 16 ms (median 6 ms) | p95 < 200 ms |
| Abnormal observation → alert raised | p95 93 ms, 19 of 19 probes alerted: **biased**, see the corrected probe below | p95 < 30 s |
| Abnormal observation → on the insights timeline (reported, no budget) | median 1.06 s, max 1.3 s (the probe polls once a second): **biased** the same way | — |

The services' own server spans agree: monitoring's batch endpoint p95 16 ms, care-management's case list p95 5 ms,
insights' dashboard p95 24 ms and the other insights reads p95 ≤ 6 ms; the BFF adds about 10 ms at p95.

**The alert probe measured the wrong alert until [#286](https://github.com/artemsemdev/CareBridge/issues/286).** Every
alert number in this section before #286, here and in the #272 table below, is biased. The probe took the first alert of
its case and the first alert entry of the case's timeline, but setup discharges the probe cases up to 20 days back, so
care-management's milestone scheduler soon marks some of their milestones missed and monitoring raises a High
missed-milestone alert for each, before the probe's reading. The alert list puts the older of two High alerts first, so
the probe measured that alert: its latency was negative, `Math.max(0, …)` turned it into 0 ms and the probe counted as
alerted whether or not its own alert came; on the timeline it found the older alert's entry, projected long before. In
the k6 logs of the #272 runs, 13 of 19 probes (both runs) had negative values. The probe now waits for the
`threshold.heart-rate` alert whose `observationId` is its own reading's, then for that alert's `alert-raised` timeline
entry, and a negative latency fails the run (`alert_raised_latency: min >= 0`). Two runs with it (2026-12-05, the
machine above, AppHost alone on it, the #272 pool caps and the insights fix of
[#280](https://github.com/artemsemdev/CareBridge/issues/280), below); the old probe's view is a diagnostic in the same
runs, which also read the case's first alert as the old probe did:

| Budget | Run 1 | Run 2 | Budget |
|---|---|---|---|
| Ingestion | 36,020 observations in 180 s, 0 errors | 36,020 in 180 s, 0 errors | 200/s, < 1 % errors |
| Ingestion acknowledgment | p95 14 ms | p95 13 ms | p95 < 200 ms |
| Dashboard read | p95 21 ms | p95 20 ms | p95 < 300 ms |
| Case list | p95 13 ms | p95 11 ms | p95 < 200 ms |
| Abnormal observation → alert raised (its own alert) | p95 39 ms (median 22 ms, 7 to 45 ms), 19 of 19 | p95 35 ms (median 22 ms, 7 to 39 ms), 19 of 19 | p95 < 30 s |
| Probes whose first alert was an older missed-milestone alert (the old probe's view) | 13 of 19 (it would have reported p95 24 ms, 19 of 19) | 7 of 19 (p95 35 ms, 19 of 19) | — |
| Abnormal observation → its alert on the insights timeline (reported, no budget) | 6 of 19 within 60 s: median 30.4 s, p95 52.1 s | 5 of 19 within 60 s (the first five probes): median 1.09 s, max 1.26 s | — |
| The same, as the old probe saw it | 15 of 19, median 90 ms | 7 of 19, median 1.08 s | — |

**The alert budget holds by a wide margin:** monitoring evaluates the rules from its durable local queue, without the
broker, so a probe's own alert is raised in tens of milliseconds, and the corrected p95 is close to the biased one.
**The timeline numbers were the misleading ones:** the old probe often found an older alert's entry that was already
there, and so hid that most probes' own `alert-raised` does not reach insights within a minute under this load. Insights
logged no concurrency failure in either run (only the `pk_case_state` noise below), while the emulator's namespace
answered `50002 ... is being throttled` to the contexts: the delay is the Service Bus emulator's throttling, measured in
[#287](https://github.com/artemsemdev/CareBridge/issues/287) ([below](#the-service-bus-emulators-ceiling)). It does not
touch the alert budget, which ends at monitoring.

**Bottleneck found and fixed.** The first full-rate runs failed the ingestion budgets: two thirds of the batches
answered 500 and the reads had multi-second tails. The services' error logs showed
`53300: sorry, too many clients already`: one PostgreSQL server holds every context's database and the BFF's, each API
opens two connection pools (EF Core and Wolverine's message store), and the container's default of 100 connections ran
out at 200 observations a second. The local container now starts with `max_connections=400`
(`CareBridgeHostingExtensions.LocalMaxConnections`, run mode only).

**Fixed for Azure in [#272](https://github.com/artemsemdev/CareBridge/issues/272).** The generated Flexible Server
used the Burstable `Standard_B1ms` SKU: 50 connections, 35 of them for users
([limits](https://learn.microsoft.com/azure/postgresql/configure-maintain/concepts-limits#maximum-connections)), while
the BFF's pool alone could take 30 and the six APIs' pools were uncapped (Npgsql's default is 100 each). Every pool now
has a `Maximum Pool Size` in its connection string (7 per context API pool, 20 for the BFF, 5 per migrator pool,
`CareBridgePostgresConnectionBudget`), the context APIs run at most 2 replicas, and the server is a Burstable **B2s**
(414 user connections): the worst case, a deployment with two revisions of every app, is 396 connections.
B1ms could not hold the pools even at one replica, and Burstable servers have no built-in PgBouncer.
[ADR-017](../decisions/017-azure-container-apps-hosting.md#connection-budget-272) has the options, the arithmetic and
the cost (+$13.57 to +$37.23 a month).

The caps apply in run mode as well, so this suite now runs with the pools a replica has in Azure. **With the caps, every
budget still holds** (2026-12-05, the machine above, AppHost alone on it):

| Budget | Without caps | With the #272 caps | Budget |
|---|---|---|---|
| Ingestion | 36,000 observations in 180 s, 0 errors | 36,020 in 180 s, 0 errors | 200/s, < 1 % errors |
| Ingestion acknowledgment | p95 14 ms | p95 22 ms | p95 < 200 ms |
| Dashboard read | p95 22 ms | p95 37 ms | p95 < 300 ms |
| Case list | p95 12 ms | p95 20 ms | p95 < 200 ms |
| Abnormal observation → alert raised | p95 22 ms, 19 of 19 (biased: 13 of 19 probes measured an older alert, #286) | p95 27 ms, 19 of 19 (biased: 13 of 19 measured an older alert) | p95 < 30 s |

Requests sometimes wait for a pooled connection, so the tails grow by about 10 ms and stay far inside the
budgets. A first run with the caps, while other tests loaded the machine, gave the same picture (p95 23, 36 and 20 ms).

**Insights' alert projection: found and fixed in [#280](https://github.com/artemsemdev/CareBridge/issues/280).** Runs with
the #272 pool caps (7 connections per context API pool) showed insights losing races on `alert-raised`: every alert event
of a UTC day and severity adds to one `alert_stats_daily` row, which the projection read, added to and wrote back under
the row's `xmin` token. Setup's 200 cases raise a few hundred missed-milestone alerts within seconds, so nearly every
concurrent handler lost (`DbUpdateConcurrencyException`), the five short retries of `InsightsEventsHandler` ran out and the
event was dead-lettered. `alert-raised` is the only consumed event whose only update is that row, and every logged
exception came from it. The count is now one atomic `INSERT ... ON CONFLICT (day, severity) DO UPDATE SET n = n +
excluded.n`, the last statement before the commit: a concurrent writer waits for the row instead of failing
([`ProjectionWriter`](../../src/Contexts/Insights/Insights.Api/Infrastructure/Projections/ProjectionWriter.cs)).
`ConcurrencyTests` reproduce the race: before the fix, 38 of 39 projections at once lost it, and 12 of 40 alert events
sent over the emulator were dead-lettered. Measured with the caps (2026-12-05, the machine above, AppHost alone on it):

| Insights under the k6 load | Before #280 | After #280 (3 runs) |
|---|---|---|
| `DbUpdateConcurrencyException`s | 775 (705 and 814 in the #272 runs) | 0, 0, 0 |
| Dead letters | 21 (20 and 21 in the #272 runs) | 0, 0, 0 |
| Probe alerts on the insights timeline within 60 s (biased, #286) | 15 of 18 | 17 of 19, 6 of 18, 18 of 18 |
| Abnormal reading → on the insights timeline (reported, no budget; biased, #286) | median 57 ms, p95 43.3 s | median 11.2 s, 57 ms, 9.1 s; p95 51.4 s, 13.6 s, 35.8 s |

Every budget above held in every run. **The timeline latency is not insights' any more:** it is the time the Service Bus
emulator takes to deliver, and it varies from run to run. In the first run after the fix, the first probe's `alert-raised`
reached notifications, audit, coordination and insights together, 45 s after monitoring sent it, and insights projected it
at the first attempt in 46 ms; in the second, the other consumers got it after 67 to 70 s and insights not within the
trace. Sampled every 5 s during the third run, insights' inbox never held more than 40 messages and its sessions were
idle, yet it archived only about 3,000 events while 36,000 observations were recorded: the emulator delivers well below
200 messages a second to a subscription under this load. Two follow-ups remained, outside #280: the broker's delivery
rate under load ([#287](https://github.com/artemsemdev/CareBridge/issues/287), measured in
[The Service Bus emulator's ceiling](#the-service-bus-emulators-ceiling)), and the probe itself, which took the
first alert of its case, so 10 or 11 of the 18 or 19 probes of each run above measured an older missed-milestone alert
and its timeline entry instead of their own (the negative "alert raised after" values in the k6 log). The probe rows of
this table are biased by it; [#286](https://github.com/artemsemdev/CareBridge/issues/286) fixed the probe, and its runs
are in the corrected table above.

**Expected noise in the error logs.** The BFF's `IOException: The encryption operation failed` lines are k6 closing its
TLS connections at the end of the run. The runs above also logged `23505 ... "pk_case_state"` from insights when setup
opened its 200 cases: intake publishes `case-opened` and `case-status-changed` in one transaction, insights' listeners
projected both at once, and each inserted the new `case_state` row; the loser was retried within milliseconds, but EF
Core logged each attempt as an error. Fixed in [#318](https://github.com/artemsemdev/CareBridge/issues/318): the
projection writer locks each state row before it reads it
([`ProjectionRowLocks`](../../src/Contexts/Insights/Insights.Api/Infrastructure/Projections/ProjectionRowLocks.cs)), so
the second event waits for the first and merges into its row. `StateRowRaceTests` reproduce the race: before the fix,
12 of 12 intakes projected at once lost it.

### The Service Bus emulator's ceiling

**Cross-context latencies measured under the k6 load are a measure of the local Service Bus emulator, not of
CareBridge.** The emulator throttles its namespace at a few dozen messages a second, while the ingestion budget alone
publishes 200 `observation-recorded` events a second. Measured in
[#287](https://github.com/artemsemdev/CareBridge/issues/287) (2026-12-06).

**What Microsoft documents.** The [emulator overview](https://learn.microsoft.com/azure/service-bus-messaging/overview-emulator)
lists quotas for entity counts, 10 concurrent connections, 200 concurrent receive requests per entity, the message size
(256 KB) and the time to live (1 hour), and says the emulator "is intended for development and test scenarios,
specifically for sequential testing use cases", with no SLA. It names no throughput limit, and the emulator's
`Config.json` has no setting for one. The emulator answers the excess with error 50002, `The request was terminated
because the namespace sbemulatorns is being throttled ... Please wait 10 seconds and try again`. The client, Azure.Messaging.ServiceBus 7.21, then holds every operation of the throttled sender or
receiver for 10 seconds (its retry policy's server-busy wait) and retries, three times by default
(`Messaging:BrokerMaxRetries`); a send that is still throttled fails, and the event stays in Wolverine's outbox to be
sent again. So the limit below is measured, not documented.

**How it was measured.** A throwaway harness (not in the repository) against the same images as the AppHost on Apple
Silicon: `servicebus-emulator` 2.0.1 on Azure SQL Edge (`azure-sql-edge:latest`, 15.0.2000.1574, arm64), an Apple M1
Max with Docker Desktop (8 GB VM), nothing else running in the stack. It receives the way Wolverine 6.67's listener does
(`ReceiveMessagesAsync` of up to 20 messages, prefetch 0, a 250 ms pause after an empty receive, each message completed
one at a time behind the receive loop), with one client, so one AMQP connection, per simulated context. A `load` topic
with two subscriptions stands for `observation-recorded` (insights and audit), and a `probe` topic with four for
`alert-raised`, with one probe message every 2 s.

| Load on the emulator | Result |
|---|---|
| No load: a probe message to four subscriptions | delivered to all four after p50 38–52 ms |
| Drain 1,000 messages from one subscription, Wolverine's pattern | received at 110/s; completed at 37/s (each complete about 21 ms, one at a time) |
| The same, completes in parallel; with prefetch 100 | 83/s; 88/s |
| Sending only, 20/s and 40/s (a batch every 100 ms, or 40 at once every second), 20 s each | every message accepted, batches in 10–20 ms, no throttling |
| Sending only, 80/s | throttled after 8.6 s; 39/s accepted on average, a batch took p50 10 s |
| Sending only, 200/s (the k6 rate), 20 s | throttled after 3.8 s; 45/s accepted over 84 s, batch p50 20.6 s and p95 49.5 s, 10 of 200 batches failed after the client's retries |
| Sending as fast as possible for 15 s, to topics with 1, 2 and 4 subscriptions; to all three at once | 36, 39 and 39/s; 41/s together (throttle pauses included) |
| 20/s to the `load` topic, received by both subscriptions | 20/s delivered to each, p50 36 ms, p95 43 ms; no throttling |
| 40/s, received by both subscriptions | throttled after 10 s; 22/s accepted; `load` p95 28 s, probes p50 10 s and p95 37 s |
| 200/s, received by both subscriptions, 30 s | 49/s accepted, 68 of 300 batches failed; during the run each `load` subscription got 5.9 messages a second; deliveries p50 128–136 s; probes p50 36–104 s |

What this shows:

- **The limit is the namespace's, and it counts every message.** Throttling starts somewhere between 60 and 80 messages
  a second, counting the messages sent and the messages received: sending 40/s alone is fine, 40/s plus its 80
  deliveries is not, nor is sending 80/s alone (whether completes count as well could not be separated). It does not
  grow with the number of subscriptions or topics (36 to 41/s sent in every combination), and the CPU of the emulator
  and of SQL Edge stayed far from saturated (`docker stats`: mostly under 30 % of one core, peaks under 80 %), so it is
  a rate limit, not exhausted hardware (inferred: the emulator's source is not public).
- **A throttle stops everything for 10 seconds at a time.** Each throttled sender and receiver waits 10 s, so deliveries
  come in bursts and a single message sent during a throttle (a probe's `alert-raised`) waits tens of seconds behind
  them, on every subscription. This is the 45–70 s delay seen in #280 and the probes that did not reach the insights
  timeline within a minute.
- **Wolverine's settings are not the cause.** Prefetch and parallel completes change a drain by a few messages a
  second, and they cannot lift a namespace limit that the sends alone reach. Wolverine 6.67 completes the messages of a
  listener one at a time (about 37/s against the emulator's 21 ms per complete); that is not configurable in Wolverine
  6.67, and it is still well above what the emulator delivers to a subscription under this load (5.9 a second at
  200/s). The listeners keep their
  defaults (batches of 20, prefetch 0, one connection per context, the durable inbox), and the Bicep for Azure is
  unchanged.

**In the real stack.** A shortened k6 run (2026-12-06, the machine above, AppHost alone on it, 60 s measured after the
30 s warm-up) met every budget: 12,020 observations in 60 s, acknowledgment p95 17 ms, dashboard p95 24 ms, case list
p95 12 ms, alert raised p95 44 ms for 7 of 7 probes. Monitoring's outbox and the consumers' inboxes, sampled every
10 s, show where the events waited:

- When the load stopped, monitoring had stored 15,425 observations (warm-up included), and 14,207 of their
  `observation-recorded` events were still unsent in its outbox; insights had received 20 of them and audit 200. In the
  73 s after the load the outbox shrank by 32 events a second.
- Of the 468 `alert-raised` events (setup's missed-milestone alerts and the probes), insights had received 20 when the
  load stopped. None of the 7 probes' alerts reached the insights timeline within 60 s.
- No consumer's inbox ever held more than 37 messages waiting: the listeners waited for the broker, not the other way
  round.

**Reading the numbers.** The budgets do not depend on the broker: ingestion, the reads and the alert budget (monitoring
raises the alert from its durable local queue) end before Service Bus. Any latency that crosses a context, such as
"Abnormal observation → its alert on the insights timeline", reports the emulator's throttle cycles under the k6 load,
and so differs between machines and runs. The runner's emulator (amd64, SQL Server 2022) was not measured with the
harness; its run in [Measured](#measured) (median 16.1 s, p95 46.2 s) is consistent with the same 10-second cycles.
Without load, a hop through the emulator takes about 350 ms in the [recorded trace](#trace-waterfall). Measuring
cross-context latency at this rate needs a real Service Bus namespace, which this demo never deploys, or a total event
rate below the emulator's limit.

### Changing a budget

Change `budgets.js` and the table above in the same pull request, with the run that justifies it. A budget is never
loosened to make a red run green: a missed budget is either a regression to fix or a finding to report, with the trace
that explains it.

---

## Service level objectives

Added in [#96](https://github.com/artemsemdev/CareBridge/issues/96). The objectives of the public demo in Azure, how
they are measured and how they alert. CareBridge is never deployed from this repository
([Azure landing zone](../deployment/azure.md#a-reference-not-a-deployment)): the SLOs, their alerts and the workbook
are Bicep that whoever applies `infra/azure` gets, compiled, linted and tested offline.

### Objectives

| SLO | Objective | SLI (good events / valid events) | Window |
|---|---|---|---|
| **Availability** | **99.5 %** | BFF server requests that do not answer 5xx, plus availability-test results that pass, divided by all of them | 30 days, demo hours only |
| **BFF latency** | **p95 < 500 ms**, stated as "95 % of requests faster than 500 ms" | BFF requests to the context APIs (`/api/...`) that take less than 500 ms, divided by all of them | 30 days, demo hours only |

- **Demo hours** are the hours in which the demo is meant to be up: by default 08:00–20:00 UTC, Monday to Friday
  (`AzureLandingZone:DemoHoursStartUtc`, `DemoHoursEndUtc`, `DemoWeekdaysOnly` in the AppHost's `appsettings.json`).
  Events outside them do not count, so a night or a weekend with the demo scaled down never burns the error budget.
- **Error budget:** 0.5 % of the availability events (about 1.3 hours of full outage in 30 days of weekday demo hours,
  or the equivalent share of failed requests) and 5 % of the latency events.
- **4xx are good events.** A 401 for an expired session or a 404 for an unknown case is the API working as designed.
  Health probes are not traced (ServiceDefaults filters `/health`), so the availability test's own requests count once,
  as test results.
- **The latency SLI leaves out** the SignalR hub (`/bff/hubs/live`, long-lived connections), the sign-in redirects and
  the SPA's static files. It covers what the user waits for: the data the SPA loads through the BFF. A context that has
  scaled to zero answers its first request after a cold start, which counts against the budget like any slow request.
- Not objectives (yet): alert freshness, event-processing lag and notification delivery. Their signals exist
  (`carebridge.alerts.raised`, the Wolverine handler metrics, `carebridge.delivery_attempts.failed`) and the workbook
  shows them; see the [metric catalog](observability.md#metric-catalog-what-the-workbook-charts).

### Where the data comes from

Every container app (the BFF and the six context APIs) exports its OpenTelemetry logs, metrics and traces with the
Azure Monitor exporter in ServiceDefaults when the AppHost has given it `APPLICATIONINSIGHTS_CONNECTION_STRING`, which
it does only when published. The BFF's server spans become `AppRequests` rows with `AppRoleName == "bff"` in the Log
Analytics workspace behind Application Insights; the standard availability test writes `AppAvailabilityResults`. The
consumer spans of the BFF's live relay (#301) are `AppRequests` rows of `bff` as well, without a `Url` and with result
code `0`, so the availability SLI keeps only the rows with a `Url` (`isnotempty(Url)`), the HTTP requests.
Locally nothing goes to Azure: `aspire run` exports to the Aspire dashboard only.

The **availability test** (`cb-<env>-webtest-bff`, a standard test) calls `GET https://bff.<environment domain>/health/ready`
every 10 minutes from three US locations (East, North Central, South Central), expects `200` and checks the TLS
certificate. Readiness includes the BFF's database, so the test fails when the BFF cannot serve a signed-in user.
At 10 minutes from three locations it runs 13,100 times a month, $6.57 at the published price (below).

### Burn-rate alerts

Each SLO has three [multi-window, multi-burn-rate](https://sre.google/workbook/alerting-on-slos/) alerts. An alert fires
while the budget burns at least its rate over both its long and its short window, so it is fast for a real outage and
stops soon after recovery, and a short blip does not page anyone:

| Rule | Long window | Short window | Burn rate | Budget spent at that rate | Severity | Evaluated every | Minimum events in the long window |
|---|---|---|---|---|---|---|---|
| `fast` | 1 hour | 5 minutes | 14.4 | 2 % in 1 hour | 1 (page) | 5 minutes | 10 |
| `medium` | 6 hours | 30 minutes | 6 | 5 % in 6 hours | 2 (page) | 15 minutes | 30 |
| `slow` | 1 day | 2 hours | 3 | 10 % in 1 day | 3 (ticket) | 1 hour | 60 |

With a 0.5 % budget the availability rules fire at error ratios of 7.2 %, 3 % and 1.5 %; with a 5 % budget the latency
rules fire when 72 %, 30 % and 15 % of the requests are slower than 500 ms. The minimum number of events keeps a quiet
demo from paging on its first failed request: with the availability test alone there are 18 results an hour.

The six rules are scheduled query rules, `cb-<env>-slo-<availability|latency>-<fast|medium|slow>-burn`, on the Log
Analytics workspace (`infra/azure/slo-alerts/`). They notify the environment's action group `cb-<env>-ag-ops`
(`infra/azure/alert-routing/`), whose e-mail receiver is the deployment input `CAREBRIDGE_ALERT_EMAIL` (Aspire parameter
`alert-email`). Without it the action group has no receiver and the alerts show in the portal only (Monitor > Alerts).

### Dead-letter alerts

Not SLOs, but they live next to them in `infra/azure/slo-alerts/` and notify the same action group (#278). A dead letter
can be in two places ([messaging guide §7–8](../developer/messaging.md#7-error-policy)), and each has its rule:

| | `cb-<env>-servicebus-dead-letters` | `cb-<env>-wolverine-dead-letters` |
|---|---|---|
| Kind | Metric alert on the Service Bus namespace | Log alert (scheduled query rule) on the Log Analytics workspace |
| Watches | The subscriptions' native dead-letter sub-queues: `MaxDeliveryCount` exceeded, time to live expired | Each context's `wolverine_dead_letters` table: handler failures (three attempts, or a non-transient error at once) and the sub-queue messages the context drained |
| Signal | `DeadletteredMessages` (`Microsoft.ServiceBus/namespaces`), aggregation **Maximum**, split by `EntityName`: one time series per topic, topics added later included | The `carebridge.messaging.dead_letters` gauge in `AppMetrics`, store `wolverine`: the latest value per context (`AppRoleName`) |
| Condition | Greater than 0 | At least one context's latest value greater than 0 (one result row or more) |
| Window, frequency | 15 minutes, every 15 minutes, at any hour | 15 minutes, every 15 minutes, at any hour |
| Severity | 3 (ticket); resolves by itself | 3 (ticket); resolves by itself |
| Runbook | [Dead-letter replay](../runbooks/dead-letter-replay.md), named in the description | The same |

The log alert's query:

```kusto
AppMetrics
| where TimeGenerated > ago(15m)
| where Name == "carebridge.messaging.dead_letters"
| where tostring(Properties["carebridge.dead_letter.store"]) == "wolverine"
| summarize arg_max(TimeGenerated, Sum) by AppRoleName
| where Sum > 0
| project Context = AppRoleName, DeadLetters = Sum, LastReported = TimeGenerated
```

**What the gauge counts.** Each context's dead-letter monitor (`DeadLetterMonitor`, every
`Messaging:DeadLetterPollInterval`, 30 s) reads the number of rows in its `wolverine_dead_letters` table from Wolverine's
message store and publishes it with the tag `carebridge.dead_letter.store=wolverine`; the Azure Monitor exporter writes
it to `AppMetrics` with the value in `Sum`. A replayed row leaves the count once the context moves it back into its
inbox, a purged one at once. The rule has no dimensions, so it is one time series; the alert's search results name the
contexts.

**What each one misses, and why both exist.** The log alert sees a context only while it runs and exports the gauge:

- **Scaled to zero or down.** No rows reach the workspace, so the rule sees nothing and resolves after two clear
  evaluations, although the rows are still in the table: resolved does not mean handled. A context scales to zero
  5 minutes after its last HTTP request and exports metrics about once a minute (the exporter's default), so it
  usually reports a dead letter before it goes quiet; one in the last minute or so before it scales in is seen only
  when it next runs. Messages the broker dead-letters for a context that is not running stay in the sub-queue, where
  the metric alert sees them.
- **Database down.** Counting fails (logged, retried every interval) and the gauge keeps reporting the last count it
  took, so it is stale until the database answers. Nothing can be dead-lettered into the table meanwhile either:
  Wolverine pauses the listener and the broker keeps the messages.
- **Just started.** Until the first count, the context reports no value.
- **Ingestion stopped.** At the workspace's daily cap (0.5 GB) no rows arrive and the rule stays quiet.

The metric alert reads the broker, so it needs no running context, but a running context drains the sub-queues into
its table, where only the log alert sees them. The `bff` subscriptions are drained by nobody (the BFF has no
Wolverine inbox), so their dead letters keep the metric alert firing until someone deletes them.

### Where to see them

The operations workbook, **CareBridge operations (cb-&lt;env&gt;)** (`infra/azure/workbook/`), shows both SLOs over the last
30 days (attainment and remaining error budget), the availability test per location, the BFF's p95 against 500 ms,
and the RED metrics and domain metrics it is built from ([observability](observability.md#azure-monitor-in-the-deployed-demo-96)).

### What the SLOs cost

Prices from the [Azure Retail Prices API](https://prices.azure.com/api/retail/prices), region `eastus`, retrieved
2026-12-05:

| Item | Retail meter | Monthly |
|---|---|---|
| Availability test, 3 locations every 10 minutes (13,133 runs) | "Standard Web Test Execution" $0.0005 per run | $6.57 |
| 2 log alert rules evaluated every 5 minutes | "Alerts System Log Monitored at 5 Minute Frequency" $1.50 | $3.00 |
| 4 log alert rules evaluated every 15 minutes or less often | "Alerts System Log Monitored at 15 Minute Frequency" $0.50 | $2.00 |
| Action group e-mails | "Emails": first 1,000 a month free | $0 |
| Service Bus dead-letter alert (#278): one time series per topic, 21 topics | "Alerts Metric Monitored" $0.10 per time series a month (the meter's first 10 a month are free, $1.10 if nothing else uses them) | $2.10 |
| Wolverine dead-letter alert (#278): 1 log alert rule evaluated every 15 minutes, no dimensions | "Alerts System Log Monitored at 15 Minute Frequency" $0.50 | $0.50 |
| Workbook | No charge | $0 |
| **Total** | | **$14.17** |

The telemetry itself is ingested into the environment's Log Analytics workspace, under its daily cap
(`AzureLandingZone:LogDailyCapGb`, 0.5 GB). If the cap is reached, ingestion stops until the next day and the SLO
queries see no events; the minimum event counts then keep the alerts quiet rather than firing on missing data.

---

## Trace waterfall

[`traces/abnormal-observation-to-alert-task.trace.json`](traces/abnormal-observation-to-alert-task.trace.json) is one
complete distributed trace, kept as the source for a waterfall diagram: an abnormal heart rate through monitoring, its
rule evaluation, the alert and every context that reacts to it. It is the first alert probe of the local reference run
in [Measured](#measured), recorded while the full load was running.

**How it was captured.** `run.ts` generates a trace id for each run, and k6 sends the first probe's reading with a W3C
`traceparent` header carrying it (`00-<trace id>-<span id>-01`). Monitoring continues that trace, and Wolverine carries
it across the durable local queue and Service Bus to every consumer. Ten seconds after k6 ends, `run.ts` exports the
trace from the Aspire dashboard with `aspire otel traces --trace-id <id> --format Json` (in every run's results as
`probe-trace.json`); the file here is that export, indented. It holds only synthetic ids, table and topic names and
parameterized SQL: no readings, no names, no credentials.

**What it shows** (816 ms end to end, 122 spans, 89 of them PostgreSQL commands; times from the start of the request):

| Start | Duration | Service | Span |
|---|---|---|---|
| 0 ms | 6 ms | monitoring | `POST /api/v1/observations:batch` stores the reading and stages `observation-recorded` and the rule evaluation in the outbox |
| 6 ms | 58 ms | monitoring | `EvaluateObservationRules` from the durable local queue `rule-evaluation`: the heart-rate rule fires, the alert is stored and `alert-raised` staged |
| 64 ms | — | monitoring | `alert-raised` sent to its topic |
| 411–418 ms | 11–19 ms | coordination, insights, audit, notifications | the four subscriptions receive `alert-raised` within 7 ms of each other: coordination's `CreateAlertTask`, insights' `ProjectEvent`, audit's `AuditEvent`, notifications' `NotifyAlertRaised` |
| 437 ms | 26 ms | notifications | `SendNotificationEmail` from the local queue `email-delivery` (Mailpit locally), then `notification-sent` |
| 755–769 ms | 10–18 ms | insights, audit | `task-created` from coordination, projected and audited |
| 797–810 ms | 5–19 ms | audit, insights | `notification-sent` (two notifications), audited and projected |

The handlers themselves take milliseconds; most of the time between the steps is the hop from a service's outbox
through the Service Bus emulator to the subscriptions, about 350 ms each.

### The waterfall diagram

[![Waterfall of one abnormal reading: monitoring, the alert, the task, the notifications, the projections and the SignalR pushes](../images/delivery/alert-latency.png)](../diagrams/delivery/alert-latency.waterfall.html)

[Interactive waterfall](../diagrams/delivery/alert-latency.waterfall.html) · [dark PNG](../images/delivery/alert-latency-dark.png) ·
[source](../diagrams/delivery/alert-latency.waterfall.json)

The diagram is drawn from a second trace, recorded without load so that the hops are not queued behind other work,
and it adds the last step the probe trace cannot show: the SignalR pushes. On a local `aspire run` of commit
`21003e1` (Release, Service Bus emulator, 2026-12-05), one heart rate of 135 /min was posted to monitoring with a
`traceparent`, while a WebSocket client signed in as Cora through the BFF recorded when each push arrived, on the same
clock as the spans. The export is [`traces/abnormal-reading-to-live-push.trace.json`](traces/abnormal-reading-to-live-push.trace.json)
(874 ms, 140 spans) and the pushes are in
[`traces/abnormal-reading-to-live-push.live-pushes.json`](traces/abnormal-reading-to-live-push.live-pushes.json).

| From the start of the request | Step |
|---|---|
| 12 ms | monitoring answers 200: reading, outbox and rule job committed |
| 78 ms | the heart-rate rule has raised the alert; `alert-raised` sent |
| 369 ms | `alertChanged` reaches Cora's browser |
| 419–428 ms | insights, notifications, audit and coordination receive `alert-raised`; the task is created at 428 ms |
| 753–756 ms | `notificationReceived` and `taskChanged` reach Cora's browser |
| 874 ms | the last projection (`notification-sent` in insights and audit) ends |

When that trace was recorded, the BFF's Service Bus listener (a plain `ServiceBusProcessor`) emitted no spans, so the
three push rows are client-observed times, not spans. Since #301 the BFF records a consumer span per event in the
publisher's trace and a `push <method>` span per SignalR push under it
([developer guide](../developer/observability.md#the-bffs-live-relay)), so a new capture shows the pushes as spans of
the same trace; the diagram above still draws the client-observed times of the 2026-12-05 run.
