# Game day: the insights database stops accepting connections

**Date:** 2026-12-05
**Runbook exercised:** [Service degradation](../service-degradation.md) (with the [incident response](../incident-response.md) toolbox)
**Environment:** the local stack at commit `72f7cac` (Aspire 17 AppHost, Release build, throwaway containers), on an
Apple Silicon laptop with Docker Desktop (8 GB VM)
**Participants:** the maintainer, injecting the failure and then responding from the runbook as written at the start

---

## Goal

Check that [service degradation](../service-degradation.md) gets a responder from "the dashboard is failing" to the
cause, the mitigation and a verified recovery with only the commands it lists, and that the stack keeps the failure
contained: one context down, the BFF's circuit breaker open for it alone, its events delayed but **not lost**.

## Setup

- The AppHost started like the E2E harness does (`tests/e2e/support/apphost.ts`): `dotnet run --no-build` in Release,
  throwaway containers (`--AppHost:PersistData=false`), every Aspire parameter generated for the run, plus
  `--AppHost:StartDeviceSimulator=true` and `--AppHost:IncludeWeb=false` (no Vite dev server; the load calls the APIs).
- **Load:**
  - the device simulator at its default rate, about 5 readings a second for the four demo patients (2,027 readings in
    the 7 minutes it ran), so every context had events to handle, and the deteriorating patient raised alerts, tasks
    and notifications;
  - Omar (operations manager) signed in through `/bff/login` and Keycloak's form, as k6 does, reading the dashboard
    screen's four insights endpoints through the BFF once a second (4 requests a second), each status, `Retry-After` and
    duration logged with its UTC time. A throwaway script; any client with Omar's session cookie and `X-CSRF: 1` does
    the same.
- **Baseline** at 03:41:43, two minutes after start: every service `Running`/`Healthy`; the dashboard reads all `200`
  in 5–30 ms; device readings 183 in monitoring, insights and audit alike (the few in flight aside); alerts 2, tasks
  2, the same in every consumer; dead letters 0 in all six contexts.

## The failure

The `insights` database stops accepting connections, and its open connections are cut:

```bash
q postgres "alter database insights allow_connections false"
q postgres "select count(pg_terminate_backend(pid)) from pg_stat_activity where datname = 'insights'"   # 18
```

(`q` is the psql helper of [service degradation](../service-degradation.md#a-contexts-database-is-unavailable).) It
stands for a context losing its database while the rest of the platform is fine: in Azure, its connections exhausted on
the shared Burstable server ([#272](https://github.com/artemsemdev/CareBridge/issues/272)), its Entra role broken, or the
database dropped from a restore. Undone with `alter database insights allow_connections true`.

## Hypothesis

- Insights answers `503` with `Retry-After` (a transient database error), the BFF opens insights' circuit after about
  10 failed calls and answers `503` at once; the other contexts and screens are not affected.
- Insights' listeners stop; its events wait in its subscriptions; audit and the others keep up.
- The responder finds the context from the BFF's circuit log, the database from insights' error logs and `psql`,
  restores it, and insights catches up by itself without a restart.
- Afterwards the producer's and every consumer's counts agree, no event is handled twice, dead letters stay 0.
- In Azure the BFF's `503`s would burn the availability SLO and page through `cb-<env>-slo-availability-fast-burn`.

## Timeline (UTC)

| Time | Event |
|---|---|
| 03:32:05 | AppHost starting |
| 03:39:43 | Every context and the BFF still `Waiting`: `messaging` (the Service Bus emulator) `Running` but `Unhealthy`, its `/health` answering 500 although its log says "Application started" |
| 03:40:05 | `aspire resource messaging restart`; healthy at 03:41:03 (`aspire wait messaging`), every service healthy at 03:41:12 |
| 03:41:13 | Omar signed in; dashboard reads `200` |
| 03:41:54.0 | **Failure injected** (connections refused, 18 backends terminated) |
| 03:41:54.1 | First symptom: every dashboard read `503` with `Retry-After: 5`, from insights itself, through the BFF |
| 03:41:57.5 | Insights: "Inbox database unavailable for asb://topic/carebridge.monitoring.observation-recorded.v1/insights. Signaling listener to pause"; the listener paused at 03:41:58.7, the other three busy ones by 03:42:03.9 |
| 03:42:01 | Responder, triage step 1: `aspire describe` shows **every service `Healthy`**, insights included; no circuit warning in the BFF yet |
| 03:42:07.2 | BFF: "The insights context is failing: its circuit is open for 00:00:15" (13 s after the first failure); from 03:42:08 the reads get the BFF's own `503` with `Retry-After: 15`, in 2–7 ms. Then every 15 s: half-open, trial call fails, open again |
| 03:45:16 | Insights' readiness `Unhealthy` ("Request to .../health/ready returned 503"); the BFF's circuit log names insights |
| 03:45:42 | `aspire otel traces bff --has-error true`: only `GET /api/insights/{**rest}` fails. `aspire otel logs insights --severity Error`: Wolverine's durability agent failing, **no PostgreSQL error code in the table** |
| 03:45:5x | The exception from `--format Json`: `55000: database "insights" is not currently accepting connections` |
| 03:45:57 | `psql` from the server's side: `insights` `datallowconn = f`; 400 max connections, 17 or fewer per database: not exhaustion. **Diagnosed** |
| 03:46:04 | Containment confirmed: audit at 1,453 of 1,551 readings (in flight), no dead letters anywhere; insights' listeners logging "Inbox still unavailable ... Retrying in 00:00:30" |
| 03:46:19 | **Mitigated:** `alter database insights allow_connections true` |
| 03:46:23 | `aspire wait insights --status healthy` returns at once |
| 03:46:25.4 | BFF: trial call succeeds, "its circuit is closed"; every read `200` from 03:46:26 |
| 03:46:33–38 | Insights: "Inbox available again for asb://topic/... Restarting listener" for each of the four listeners |
| 03:46:44 – 03:47:09 | Insights drains its backlog: archived readings 807 → 1,765 while monitoring went 1,739 → 1,863, then it keeps pace |
| 03:48:02 | Feed stopped for the verification (`aspire resource device-simulator stop`) |
| 03:48:23 | **Recovered:** every verification check passes (below) |
| 03:49:49 | AppHost stopped; containers gone |

## Detection

- **First signal: the users' errors**, at once: the dashboard's reads failed with insights' own `503` the moment the
  connections were cut.
- **The BFF's circuit log** came 13 s later, and is what names the context. The runbook said it opens after about 10
  failed calls; it actually waits until half the calls of the **30-second window** failed, successes from before the
  failure included.
- **The health column lagged**: `aspire describe` still showed insights `Healthy` 7 s into the outage; it was
  `Unhealthy` when looked at again at 03:45:16.
- **In Azure** the BFF's `AppRequests` would have carried the `503`s: with the dashboard the only traffic, the short
  window's error ratio is near 100 % and the hour's above 7.2 %, so `cb-<env>-slo-availability-fast-burn` would page at
  its next 5-minute evaluation after the telemetry lands (a few minutes). The latency SLO would not: an open circuit
  answers in milliseconds.

## Following the runbook

| Step | Runbook said | What happened |
|---|---|---|
| Triage 1, which service | `aspire describe`; `aspire otel logs bff --severity Warning -n 50` | `aspire describe` printed about 100 rows (its 21 topics and 55 subscriptions are resources too) and showed insights `Healthy`. The BFF's warnings had no circuit line yet (opened 6 s later). Later, `aspire otel logs bff --search circuit` named insights at once |
| Triage 2, BFF or context | Only `/api/<context>/...` failing means that context | `aspire otel traces bff --has-error true` showed only `/api/insights/{**rest}` |
| Triage 3, what changed | Deployments, configuration | Nothing (it was injected) |
| Scenario: circuit open | It is a symptom; find why the context fails | Correct; went to the database scenario |
| Scenario: database, logs | `aspire otel logs <context> --severity Error -n 20` "shows the PostgreSQL error code" | It did not: the table output leaves out the exception, and the messages are Wolverine's ("Error trying to run durability agent commands"). The code was in `--format Json`'s `exception` field |
| Scenario: database, server side | `docker exec "$pg" psql -U postgres -c ...` | **Failed**: `fe_sendauth: no password supplied`. The runbook claimed the container's socket needs no password. Worked with the password read inside the container from `POSTGRES_PASSWORD` |
| Scenario: database, mitigate | Make it reachable; the context recovers by itself; restart only if still unhealthy a minute later | Correct, and no restart was needed. The API recovered at once and the circuit within 6 s, but the backlog only started 14–19 s after the fix: the listeners check the database every 30 s. The runbook did not say so, and a responder watching the counts might have restarted the context |
| Verify 1–4 | Healthy, requests succeed, inbox drained, dead letters 0 | All held. The dead-letter monitor of insights could not count during the outage ("counting dead letters failed"), so the gauge says nothing until the database is back |
| Verify 5, no event lost | Counts with `event_type = '...observation-recorded.v1'` | The query returned 0: the archive and the audit log store the type **without** its version. Fixed, the counts still disagreed by 98: the migrator's demo seed writes a week of readings without publishing events. Counted with `created_by is not null`, they agree |

## Recovery and verification

At 03:48:23, with the feed stopped:

| Check | Result |
|---|---|
| Health | Every service `Running`/`Healthy`; insights' `/health/ready` and `/health/live` answer `Healthy` |
| Requests | Every dashboard read `200` since 03:46:26 |
| Backlog | No `Incoming` rows in any context's inbox |
| Dead letters | 0 in `care_management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights` |
| Readings (device) | monitoring 2,027, insights' archive 2,027, audit 2,027 |
| Alerts raised | monitoring 5, insights 5, audit 5; coordination created 5 tasks |
| Tasks created | coordination 5, insights 5, audit 5 |
| Handled twice | 0 duplicate event ids in insights' archive and in audit's log |

**Impact:** 4 min 32 s (03:41:54 to 03:46:26) in which the dashboard failed: 1,087 of 1,088 reads answered `503`
(the one exception was the successful trial call). Insights' read models were up to 5 min 15 s late (until 03:47:09);
about 1,200 readings and the alerts, tasks and notifications of that time waited in its subscriptions. **No event was
lost or handled twice**, and nothing else was affected: audit, coordination and notifications kept up throughout.

## What the runbook got wrong or missed

| Finding | Change |
|---|---|
| `psql` in the PostgreSQL container needs the password, even on the socket | [Service degradation](../service-degradation.md#a-contexts-database-is-unavailable) and the [incident response toolbox](../incident-response.md#local) read it inside the container from `POSTGRES_PASSWORD` (`q <database> "<sql>"`); [high alert volume](../high-alert-volume.md) uses the same helper |
| The verification counts used versioned event types and counted seeded readings | Step 5 of [verify](../service-degradation.md#verify) counts `event_type` without the version and readings `where created_by is not null`, and adds the duplicate check |
| `aspire otel logs` hides the exception in its table, shows local times, and its JSON has no timestamps | The database scenario and the toolbox show `--format Json \| jq -r '.[0].exception'`; the record converts to UTC |
| The circuit opens up to about 15 s after the context fails, and the browser first sees the context's own `503` | [How the stack degrades](../service-degradation.md#how-the-stack-degrades) and the circuit scenario say so; an open circuit burns availability, not latency |
| Listeners pause and retry every 30 s; the backlog drains only after their next check | The degradation model and the mitigation give the timings, the log lines to look for and "do not restart the context" |
| The health column lags the users' errors | Triage says to trust the errors over the health column |
| The plain `aspire describe` table is unreadable (topics and subscriptions) | Triage and the toolbox filter the services with `jq` |
| The emulator sometimes never turns healthy at start-up, and every service waits | The broker scenario has the symptom and the fix (`aspire resource messaging restart`), linking [#276](https://github.com/artemsemdev/CareBridge/issues/276) |
| The dead-letter gauge is blind while the context's database is away | Verify step 4: check dead letters after the recovery |
| Locally, events wait in a subscription for one hour at most (the emulator's maximum time to live); in Azure Standard, indefinitely | Not observed (the outage lasted 4.5 minutes); stated in [how the stack degrades](../service-degradation.md#how-the-stack-degrades) from the emulator's documented quotas |

## Follow-ups

- **No alert rule for dead letters, a broken audit chain or dropped access-audit events** (left for this game day by
  #96). This failure produced no dead letters, so it adds no evidence either way. Decision: keep them on the workbook
  and in the incident checklist for now, and add one scheduled query rule in a follow-up, not in #98 (it changes the
  AppHost, the generated Bicep and `AppHostAzureMonitorTests`): `carebridge.messaging.dead_letters` above 0 for
  15 minutes, severity 3, evaluated every 15 minutes, to `cb-<env>-ag-ops` (about $0.50 a month). **Done in #278**
  for dead letters: that rule (`cb-<env>-wolverine-dead-letters`) and a metric alert on the broker's dead-letter
  sub-queues (`cb-<env>-servicebus-dead-letters`); the audit chain and access-audit events still have none.
- The emulator's start-up flake: [#276](https://github.com/artemsemdev/CareBridge/issues/276).
- Connection exhaustion on the Azure server, the realistic cause of this failure in Azure:
  [#272](https://github.com/artemsemdev/CareBridge/issues/272).

## Clean-up

The AppHost was stopped with Ctrl+C (SIGINT to its process group) at 03:49:37 and was gone at 03:49:49, with its
containers; the throwaway containers had no volumes. The `insights` database was already accepting connections again.
No secret, connection string or payload was written to this record; the case and event ids involved are synthetic.
