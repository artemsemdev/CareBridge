# Dead-letter replay

**Document type:** Operational runbook
**Last updated:** 2026-12-05
**Replaces:** the v0.6 *Failed Message Processing* runbook (retired with #92)

---

## When to use it

- The Azure alert `cb-<env>-wolverine-dead-letters` fired (#278, severity 3): a context reports rows in its
  `wolverine_dead_letters` table, usually handler failures. Its search results name the context (`Context`, the
  `AppRoleName`) and the count; continue below. It resolves by itself when the context's count is back to 0, but also
  when the context scales to zero and stops reporting, so check with `list` even after it resolved.
- The Azure alert `cb-<env>-servicebus-dead-letters` fired (#278, severity 3): a topic's subscription holds dead-lettered
  messages in its native dead-letter sub-queue. The alert names the topic (`EntityName`), not the subscription; each
  subscription is named after the context that reads it ([messaging guide §5](../developer/messaging.md#5-topology)).
  Most often the context is down or scaled to zero and has not drained its sub-queue yet: once it runs, the messages
  move into its `wolverine_dead_letters` table, this alert resolves at its next evaluation (every 15 minutes) and the
  Wolverine alert above takes over; then continue below.
  The BFF's `bff` subscriptions are the exception: the live-update listener dead-letters a malformed event natively and
  nothing drains it, so the alert stays until someone inspects and deletes it with Service Bus Explorer in the portal
  (this tool reads a context's database only).
- The `messaging-dead-letters` health check of a context is `Degraded`, or the `carebridge.messaging.dead_letters`
  gauge is above 0 (Aspire dashboard locally; in Azure the workbook's *Dead letters per service and store* panel,
  which the [runbooks](README.md#alert-or-symptom-to-runbook) check in every incident: the alerts above miss a context
  that is scaled to zero).
- A context logs "dead letters grew" warnings.
- After an outage, a bad deployment or a rollback, to hand back what failed meanwhile
  ([deployment rollback](deployment-rollback.md), [incident response](incident-response.md)).

## What you are dealing with

Each bounded context keeps its dead letters in **its own database**, table `wolverine.wolverine_dead_letters`
([messaging guide §7–8](../developer/messaging.md#7-error-policy)):

| How a message got there | Typical cause | Fix before replaying |
|---|---|---|
| The handler failed three times (200 ms, then 1 s between attempts) | A bug, a constraint the data violates, a dependency down longer than the retries | Deploy the fix, or wait until the dependency is back |
| Dead-lettered at once: `NonTransientMessageException` | The message is invalid for good (for example no task id) | None: purge it, and fix the producer if it keeps coming |
| Dead-lettered at once: `JsonException`, `WolverineSerializationException`, `UnknownMessageTypeNameException` | A contract the consumer does not understand (an unannounced breaking change, a new version deployed to the producer first) | Deploy the consumer that understands it (ADR-016 contract policy), then replay |
| Drained from the subscription's native `$DeadLetterQueue` | The broker gave up (`MaxDeliveryCount`, time to live) before the context stored the message, for example while its database was down for long | Usually none once the context is healthy: replay |

A replay goes back to **the context's own inbox**, so only the context that failed handles the message again; no other
subscriber of the topic sees it twice. Handlers are idempotent and the inbox de-duplicates by message id, so replaying
a message that partly succeeded is safe.

**PHI.** Payloads contain patient data. The tool never prints a payload; do not copy payloads out of the table into
tickets, chats or logs. If a payload must be read to diagnose, do it in the database session and record only the message
id and the field names involved.

## The tool

`carebridge-dead-letters` (`tools/DeadLetters`, [README](../../tools/DeadLetters/README.md)) talks to the context's
database only (no Service Bus connection). The connection string comes from an environment variable,
`CAREBRIDGE_DEAD_LETTERS_DB` by default, never from the command line.

```bash
dotnet run --project tools/DeadLetters -- list [--id <id>]... [--exception <type>] [--message-type <type>] [--limit <n>] [--json]
dotnet run --project tools/DeadLetters -- replay (--id <id>... | --exception <type> | --message-type <type> | --all)
dotnet run --project tools/DeadLetters -- purge  (--id <id>... | --exception <type> | --message-type <type> | --all) --yes
```

## Steps

### 1. Find

1. Note the context (the health check's resource, or the gauge's `service.name`) and the time the count started to grow.
2. Point the tool at that context's database:
   - **Locally:** in the Aspire dashboard, open the database resource (`care-management-db`, `monitoring-db`,
     `coordination-db`, `notifications-db`, `audit-db`, `insights-db`), copy its connection string and paste it into
     the variable without echoing it: `read -rs CAREBRIDGE_DEAD_LETTERS_DB && export CAREBRIDGE_DEAD_LETTERS_DB`.
   - **In Azure:** see [Azure](#azure-documented-not-exercised) below.
3. `list`. Each entry shows the message id, when it failed, the versioned message type, the subscription it failed at,
   the source, the exception type and its message, and how often it was replayed.

### 2. Diagnose

1. Group by exception type and message type: `list --exception <type>`, `list --message-type <type>`.
2. Find the failure in the context's logs and traces by the time and the message id (Aspire dashboard: **Structured
   logs**, filter on the context; Azure: Application Insights, `AppTraces` and `AppExceptions` for the container app).
3. Decide per group with the table above: **replay after a fix**, **replay now** (the dependency is back), or
   **purge** (never valid).

### 3. Fix

Deploy the fix, or confirm the dependency is healthy (`/health/ready` of the context, the dashboard). Do not replay
before: a replay that fails again only adds attempts and raises the replay count.

### 4. Replay

1. Start with one message: `replay --id <id>`. The tool marks it replayable; within a few seconds the running context
   moves it back into its inbox and handles it with the normal handler, de-duplication and error policy.
2. `list --id <id>` must report `0 dead letter(s)`. If it is back with `replays: 1`, it failed again: return to step 2.
3. Then the rest of the group: `replay --exception <type>`, `replay --message-type <type>` or `replay --all`.

The context must be running: the replay is done by its durability agent, not by the tool.

### 5. Purge

For what must never be processed (`NonTransientMessageException`, test traffic, a message superseded by a later one):

1. Record in the incident or the operations log: the message ids, the message type, the exception and why it is
   discarded. No payload.
2. `purge --id <id>... --yes` (or by exception or message type). It deletes them for good.

### 6. Verify

- `list` reports `0 dead letter(s)` (or only what you chose to keep).
- The context's `messaging-dead-letters` health check is `Healthy` again and the gauge is back to 0 (within
  `Messaging:DeadLetterPollInterval`, 30 s by default).
- The business effect happened once: for example the milestone is completed, the notification exists, the audit record
  is there.

## Escalate

- Dead letters that keep coming back after a replay (`replays` above 1) or that grow faster than you can diagnose: a
  bug in the consumer or an incompatible producer; treat it as an incident ([incident response](incident-response.md#severity))
  and consider a [rollback](deployment-rollback.md) of the deployment that started it.
- Several contexts dead-lettering at once: shared infrastructure, see [service degradation](service-degradation.md).
- A purge you are unsure about: do not purge; the table keeps the message until someone decides.

## Azure (documented, not exercised)

This project does not deploy to Azure, so these steps are a reference, not something run against a real environment.

1. `az login` with an account that is a Microsoft Entra administrator of the PostgreSQL flexible server, or a member of
   a role with rights on the context database's `wolverine` schema.
2. Reach the server: from a machine on the virtual network, or after adding your client IP to the server's firewall
   for the duration of the work (remove it afterwards).
3. Set the connection string **without a password**:
   `Host=<server>.postgres.database.azure.com;Database=<context database>;Username=<your Entra user or group>;SSL Mode=Require`.
   The tool then signs in with an Entra access token from the Azure CLI login (`CareBridgeAzureCredential`).
4. Follow steps 1 to 6. The context's container app must be running (at least one replica) for a replay to happen;
   a context API scaled to zero gets one with `az containerapp update -n <context> -g <rg> --min-replicas 1` (set it
   back to `0` afterwards). Which contexts have dead letters, from the workspace:

   ```kusto
   AppMetrics
   | where TimeGenerated > ago(1h) and Name == "carebridge.messaging.dead_letters"
   | summarize arg_max(TimeGenerated, Sum) by AppRoleName, Store = tostring(Properties["carebridge.dead_letter.store"])
   | where Sum > 0
   ```
5. Messages the broker dead-lettered are drained into the table by the running context; if one is stuck in a
   subscription's `$DeadLetterQueue` (the context was down), it appears once the context is up. Never resubmit a
   dead-lettered message to the **topic**: every subscriber would get it again.

## Verification

This runbook was followed against the local stack (`aspire run`) on **2026-12-05**. The record:

- **Setup:** the whole stack with the device simulator on and no persisted data
  (`aspire run -- --AppHost:PersistData=false --AppHost:StartDeviceSimulator=true`). The fault was induced in the
  **insights** context: a trigger on `event_archive` that raises "runbook verification: event archive unavailable", so
  every event insights handled failed three times and was dead-lettered. Before the fault, `event_archive` held 44 rows
  and the emulator had 7 AMQP connections.
- **Step 1, find:** `list --limit 3` reported 201 dead letters. Each entry showed only metadata: the message id, the
  failure time, `carebridge.monitoring.observation-recorded.v1`, the subscription
  `asb://topic/carebridge.monitoring.observation-recorded.v1/insights`, the source `monitoring` and
  `Npgsql.PostgresException: P0001: runbook verification: event archive unavailable`. There was no payload and no
  patient reference. The emulator still had 7 AMQP connections while the tool ran: the tool opens none.
- **Step 2, diagnose:** by then there were 211 dead letters, all with `Npgsql.PostgresException`. 208 were
  `observation-recorded`, and there was one each of `notification-sent`, `alert-raised` and `task-created`. Decision:
  replay after the fix.
- **Step 3, fix:** dropped the trigger. Insights handled new events again: `event_archive` grew to 76 rows, and the
  dead letters stayed at 211.
- **Step 4, replay:**
  1. `replay --id 08df526c-d3e6-092c-0200-0000ff600000` answered "Marked 1". `list --id` for that id then reported
     `0 dead letter(s)`.
  2. `replay --exception Npgsql.PostgresException` answered "Marked 210".
- **Step 5, purge:** not needed, since every dead letter could be replayed. Purging, including the refusal without
  `--yes`, is covered by the resilience tests (`tests/Resilience.Tests`).
- **Step 6, verify:** `list` reported `0 dead letter(s)` nine seconds after the bulk replay. All 211 replayed message ids
  were `Handled` in the insights inbox, which means each was handled once. `event_archive` grew from 76 to 365 rows
  (the simulator kept adding events), and the emulator still had 7 AMQP connections.
- **Outcome:** the runbook worked as written. No message was lost or handled twice, and the tool printed no payload
  and opened no Service Bus connection.
