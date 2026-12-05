# Service degradation

**Document type:** Operational runbook
**Last updated:** 2026-12-05
**Replaces:** the v0.6 service degradation runbook (AKS, KEDA, Azure SQL, Cosmos DB), retired with #98

---

## When to use it

- **Azure:** an SLO burn-rate alert fires ([quality attributes](../architecture/05-quality-attributes.md#burn-rate-alerts)):
  - `cb-<env>-slo-availability-<fast|medium|slow>-burn`: more than 7.2 %, 3 % or 1.5 % of the BFF's requests and
    availability-test results fail (5xx), over the rule's long and short windows;
  - `cb-<env>-slo-latency-<fast|medium|slow>-burn`: more than 72 %, 30 % or 15 % of the BFF's `/api/...` requests take
    500 ms or longer;
  - or the availability test `cb-<env>-webtest-bff` fails (`/health/ready` of the BFF).
- **Both:** the BFF answers `503` "Service temporarily unavailable" with a `Retry-After` header, `504` "Service timed
  out" or `502` "Service unreachable" (ProblemDetails naming the context), or logs
  "The `<context>` context is failing: its circuit is open".
- **Locally:** a resource in the Aspire dashboard is `Unhealthy`, `Exited` or restarting; a screen of the SPA fails or
  shows stale data; a context logs errors in a loop.

A burn-rate alert says *that* the users are affected, not *where*. This runbook finds the failing service, keeps the
damage contained, and checks afterwards that no event was lost.

## How the stack degrades

Know what to expect before you touch anything (#92, [messaging](../developer/messaging.md#7-error-policy)):

- **The BFF protects the browser.** Per context, a call that sends nothing for 30 s ends in `504`; a context that
  cannot be reached is `502`; a `5xx` from the context passes through. One circuit breaker per context
  (`Bff:Resilience`) opens when at least half of at least 10 calls in 30 s failed; while it is open (15 s) the BFF
  answers `503` with `Retry-After` **without calling the context**, then lets one trial call through. The other
  contexts are not affected: their circuits stay closed.
- **The circuit does not open at once.** The failure ratio is taken over the whole 30-second window, successes from
  before the failure included, so under steady traffic it opens up to about 15 s after the context starts failing
  (13 s in the [game day](game-days/2026-12-05-insights-database-unavailable.md)). Until then the browser gets the
  context's own answer, for example its `503` with `Retry-After: 5`.
- **A context whose database is unavailable** answers `503` with `Retry-After` for transient database errors
  (connection refused, too many clients, the database not accepting connections, the server shutting down) and `500`
  for others; nothing is committed. Its listeners **pause** ("Paused listener at asb://topic/.../<context> — inbox
  database unavailable") and check the database again **every 30 seconds** ("Inbox still unavailable ... Retrying in
  00:00:30"); the events wait in the subscriptions. Once the database answers, the API recovers at once, but the
  backlog starts to drain only at the listeners' next check ("Inbox available again ... Restarting listener"), up to
  30 s later. Every inbox de-duplicates by message id, so a message handed back to the broker is handled once.
- **When the broker is unreachable**, every write still commits: the outbox keeps the events and relays them when
  the broker is back.
- **A context that is down** (stopped, crashing, or scaled to zero in Azure) loses nothing as long as its events wait
  in its subscriptions: indefinitely on Azure Service Bus Standard (no time to live is set), but **only one hour on the
  local emulator**, whose maximum message time to live is one hour. Events older than that expire and are dropped
  locally. Do not leave a context down for long on the local stack.

So a degradation is normally **delay, not loss**. Verification at the end proves it.

## Triage

1. **Which service?**
   - *Local:* the services' state and health, without the 70-odd topic and subscription resources that make the
     plain `aspire describe` table hard to read:

     ```bash
     aspire describe --format Json | jq -r '.resources[] | select(.resourceType == "Project" or .resourceType == "Container") | "\(.displayName) \(.state) \(.healthStatus)"'
     aspire otel logs bff --search circuit -n 20     # a circuit that opened names the context
     ```

     The dashboard's **Resources** page shows the same with the failing health checks
     (`aspire describe <resource> --format Json | jq '.resources[0].healthReports'`). A resource can still show
     `Healthy` for a while after it started failing: the health checks run on an interval, and the users' `5xx` come
     first. Trust the errors over the health column.
   - *Azure only:* the workbook's *RED per service*, or the RED query in the
     [incident response toolbox](incident-response.md#azure-only); `AppRoleName` is the service.
     `az containerapp list -g <rg> --query "[].{app:name, running:properties.runningStatus}" -o table`.
2. **Is the BFF itself failing, or a context behind it?** If only `/api/<context>/...` fails, it is that context. If
   every call fails, including `/bff/user` and `/health/ready` of the BFF, it is the BFF, its database or the identity
   provider.
3. **Since when, and what changed?** A deployment or a configuration change at that time: go to
   [deployment rollback](deployment-rollback.md).
4. **Errors or only slow?** Errors (5xx, `503` from the breaker): continue with the [scenarios](#scenarios). Only slow
   (latency burn, no errors): [slow, not failing](#slow-not-failing).

## Scenarios

### The BFF's circuit breaker is open

**Symptoms:** `503` ProblemDetails "The `<context>` service is not responding, so the request was not sent", with
`Retry-After` counting down from 15; the BFF logs `The <context> context is failing: its circuit is open for 00:00:15`
(warning), then every 15 s `...circuit is half-open` and either `...answers again: its circuit is closed` or another
open. While it is open the BFF answers in a few milliseconds: the users see errors, not slowness, so it burns the
availability SLO, not the latency SLO.

The breaker is a symptom, not a cause: it opened because the context failed. Find out why the **context** fails (the
next scenarios). Do not restart the BFF to "close" it: the circuit closes by itself once a trial call succeeds, within
15 s of the context's recovery.

- *Local:* `aspire otel logs bff --search circuit -n 20` gives the context and the times (in your local time zone:
  convert to UTC for the record); `aspire otel traces bff --has-error true -n 10` shows the failed calls
  (`bff: GET /api/<context>/{**rest} ... ERR`).
- *Azure only:* `AppTraces | where AppRoleName == "bff" and Message has "circuit" | project TimeGenerated, Message | order by TimeGenerated desc`.

### A context is down or crash-looping

**Symptoms:** the BFF answers `502` for it (then `503`); locally the resource is `Exited`, `Finished` or `Starting`
again and again; in Azure the revision is `Unhealthy` or has no running replica.

- *Local:* `aspire describe <context>`; `aspire logs <context> --tail 100` shows the start-up error (configuration,
  migration, a dependency it waits for). A context starts only after its migrator succeeded:
  `aspire logs <context>-migrator --tail 50`.
- *Azure only:* `az containerapp revision list -n <context> -g <rg> -o table` (health, replicas);
  `az containerapp logs show -n <context> -g <rg> --type system --tail 50` (crashes, probe failures, `OOMKilled`);
  `--type console` for the app's own error.

**Mitigate:** fix the cause (configuration, a failed migration job, a bad deployment: [rollback](deployment-rollback.md)),
then restart: locally `aspire resource <context> restart`; in Azure
`az containerapp revision restart -n <context> -g <rg> --revision <revision>`. A context in Azure that is merely scaled
to zero is not down: its first request starts it (a cold start, counted by the latency SLO).

### A context's database is unavailable

**Symptoms:** the context answers `503` (or `500`) for most requests; its logs show `Npgsql` errors, Wolverine's
durability agent fails in a loop ("Error trying to run durability agent commands": expected noise while the database
is away) and its listeners log "Paused listener ... inbox database unavailable"; its readiness turns `Unhealthy`.
Other contexts keep working.

- *Local:* the PostgreSQL error is in the exception, which the table output of `aspire otel logs` leaves out:

  ```bash
  aspire otel logs <context> --severity Error -n 1 --format Json | jq -r '.[0].exception' | head -1
  # Npgsql.PostgresException (0x80004005): 55000: database "insights" is not currently accepting connections
  ```

  Then check the database from the server's side. `psql` in the container needs the server's password, which the
  container holds in `POSTGRES_PASSWORD`; this reads it inside the container, so it is never typed or printed:

  ```bash
  q() { docker exec "$(docker ps -q --filter name=postgres- | head -1)" sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -d "$0" -Atc "$1"' "$1" "$2"; }
  q postgres "select datname, datallowconn, datconnlimit from pg_database where datname = '<database>'"
  q postgres "select datname, count(*) from pg_stat_activity where datname is not null group by 1 order by 2 desc"
  q postgres "show max_connections"
  ```

  `datallowconn = f` means the database refuses connections; a count near `max_connections` (400 locally) means
  connection exhaustion (`53300: sorry, too many clients already`); no answer at all means the server is down
  (`aspire describe postgres`, `docker ps`).
- *Azure only:* `az postgres flexible-server show -g <rg> -n <server> --query "{state:state, sku:sku.name}"` (a
  `Stopped` server: the [stop schedule](../deployment/azure.md#cost-guardrails-97) or someone stopped it);
  the server's metrics `active_connections` and `cpu_percent`:
  `az monitor metrics list --resource <server resource id> --metric active_connections cpu_percent --interval PT5M -o table`.
  The Burstable `Standard_B1ms` allows 35 user connections, and the APIs' pools are not capped yet
  ([performance budgets](../architecture/05-quality-attributes.md#measured), [#272](https://github.com/artemsemdev/CareBridge/issues/272)),
  so `53300` is the first suspect under load.

**Mitigate:** make the database reachable again (locally `q postgres "alter database <database> allow_connections true"`
if it was turned off; `az postgres flexible-server start -g <rg> -n <server>` or `scripts/azure/postgres-power.sh <rg> start`
for a stopped server; for exhaustion, restart the service that holds the connections). The context recovers by itself
when the database answers: the API at once, the BFF's circuit at its next trial call (within 15 s), the listeners at
their next check (within 30 s), and then the backlog drains (about 1,300 events in 30 s in the game day). **Do not
restart the context** in the meantime; restart it only if it is still `Unhealthy`, or its inbox is not draining, a
minute after the database is back.

### The broker is unreachable

**Symptoms:** every context logs Service Bus connection errors at once; writes still succeed; nothing reacts to them
(no task after an alert, timelines stale); the live push of the SPA stops.

- *Local:* `aspire describe messaging --format Json | jq '.resources[0].healthReports'` and the emulator's SQL Server
  container (`docker ps --filter name=messaging`); `aspire logs messaging --tail 50`. The emulator allows **10 AMQP
  connections**; the stack uses one per context and the BFF. A tool or test that opens more is refused.
- *Local, at start-up:* every context and the BFF stay `Waiting`, and `messaging` is `Running` but `Unhealthy`
  ("Request to http://localhost:<port>/health returned 500") long after its log says "Application started": the
  emulator's known start-up flake ([#276](https://github.com/artemsemdev/CareBridge/issues/276); it happened at the
  start of the game day). `aspire resource messaging restart`, then `aspire wait messaging --timeout 300`: healthy
  within a minute, and the services start on their own.
- *Azure only:* Service Health for Service Bus in the region; the namespace's metrics
  (`az monitor metrics list --resource <namespace id> --metric ServerErrors ThrottledRequests ActiveMessages --interval PT5M -o table`).

**Mitigate:** bring the broker back (locally `aspire resource messaging restart`, and wait for the contexts to
reconnect). The outboxes relay everything that was committed meanwhile: do not resend anything by hand.

### A backlog: events delayed

**Symptoms:** read models stale (dashboard, timelines), tasks appear late after an alert; no errors.

- *Local:* the consumer's durable inbox in its database (`q` from [above](#a-contexts-database-is-unavailable)):
  `q <database> "select status, count(*) from wolverine.wolverine_incoming_envelopes group by status"`: `Incoming`
  rows are waiting, `Handled` ones are kept for de-duplication, `Scheduled` ones fire later (alert escalations).
  The emulator has no management API to show a subscription's length, so a backlog that has not reached the inbox yet
  is visible only as the consumer's counts lagging the producer's ([verify](#verify), step 5). The
  `wolverine-inbox-count` and `wolverine-execution-time` metrics: dashboard, **Metrics**, meter `Wolverine`.
- *Azure only:* the subscription's backlog:
  `az servicebus topic subscription show -g <rg> --namespace-name <namespace> --topic-name <topic> -n <context> --query "countDetails"`;
  the workbook's *Wolverine* panels.

**Mitigate:** a context scaled to zero in Azure drains its subscriptions once a request wakes it; to drain now, set a
replica: `az containerapp update -n <context> -g <rg> --min-replicas 1` (and back to `0` afterwards). A slow handler:
find it in the spans (`aspire otel spans <context>`), fix forward.

### Slow, not failing

**Symptoms:** `latency-*-burn` without availability burn; p95 above 500 ms.

- *Local:* `aspire otel spans bff -n 200 --format Json` and the context's spans: where does the time go (the context,
  PostgreSQL, the BFF)? Compare with the [performance budgets](../architecture/05-quality-attributes.md#budgets).
- *Azure only:* the latency of the BFF's calls per context:

  ```kusto
  AppDependencies
  | where TimeGenerated > ago(1h) and AppRoleName == "bff"
  | summarize P95Ms = percentile(DurationMs, 95), Calls = sum(ItemCount) by Target
  ```

  Cold starts of contexts that scaled to zero show as a slow first call after a quiet period. If the demo needs them
  warm, `AzureLandingZone:WarmContextsDuringDemoHours` ([cost guardrails](../deployment/azure.md#cost-guardrails-97)).

## Verify

The incident is over when all of these hold, not when the first request succeeds:

1. **Healthy:** every resource `Running`/`Healthy` (`aspire wait <context> --status healthy`; Azure: every revision
   `Healthy`, the availability test passing). The BFF logged `...answers again: its circuit is closed` for the
   context; a context whose listeners paused logged "Inbox available again ... Restarting listener" for each.
2. **Requests succeed:** the screens of the affected context load; no `5xx` in the BFF's last minutes
   (`aspire otel traces bff --has-error true -n 5` shows only older traces).
3. **Backlog drained:** the consumer's inbox has no `Incoming` rows left
   (`q <database> "select status, count(*) from wolverine.wolverine_incoming_envelopes group by status"`).
4. **Dead letters 0** in every context: `q <database> "select count(*) from wolverine.wolverine_dead_letters"`, or the
   [dead-letter tool](dead-letter-replay.md#6-verify); the `messaging-dead-letters` checks are `Healthy` and the gauge
   is 0. While a context's database was away its dead-letter monitor could not count ("counting dead letters failed"),
   and the gauge, with the `cb-<env>-wolverine-dead-letters` alert that reads it, repeated the last count: check after
   the recovery, not during it.
5. **No event lost, none handled twice:** what the producer committed, each consumer has, once. Insights' archive
   (`event_archive`) and audit's log (`audit_records`) keep every event they handled, keyed by event id; the event
   type is stored without its version (`carebridge.monitoring.observation-recorded`, the version is in
   `event_version`). Stop the feed first (`aspire resource device-simulator stop`) and give the consumers a few seconds:

   ```bash
   # The migrator's demo seed writes a week of readings without publishing events: count only recorded ones.
   q monitoring "select count(*) from observations where created_by is not null"
   q insights   "select count(*) from event_archive where event_type = 'carebridge.monitoring.observation-recorded'"
   q audit      "select count(*) from audit_records where event_type = 'carebridge.monitoring.observation-recorded'"
   # Handled twice would show as duplicates:
   q insights   "select count(*) - count(distinct event_id) from event_archive"
   q audit      "select count(*) - count(distinct event_id) from audit_records"
   ```

   The same for alerts (`q monitoring "select count(*) from alerts"` against `carebridge.monitoring.alert-raised`)
   and tasks (`q coordination "select count(*) from care_tasks"` against `carebridge.coordination.task-created`).
   The counts must be equal and the duplicates 0.
6. **The SLO:** in Azure the burn-rate alert resolves by itself (`autoMitigate`) once the short window is clean; note
   the error budget spent (workbook, *SLOs*) in the incident record.

## Escalate

- Not mitigated in 30 minutes for a SEV1, 2 hours for a SEV2 ([incident response](incident-response.md#escalation)).
- Several contexts failing at once: shared infrastructure (PostgreSQL, the broker, the Container Apps environment,
  the identity provider), not the contexts.
- An Azure platform service is unavailable: Azure support.

## After the incident

- Record the timeline, the detection signal and the impact ([incident response](incident-response.md#after-the-incident)).
- If events were lost (verification step 5 disagrees), it is a SEV1 regardless of how it started: find the lost ids
  and replay them from the producer's side or rebuild the read model (insights:
  `insights-migrator --rebuild-projections`, [its README](../../src/Contexts/Insights/README.md)).
- Fix this runbook where it was wrong.
