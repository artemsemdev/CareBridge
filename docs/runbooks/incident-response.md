# Incident response

**Document type:** Operational runbook
**Last updated:** 2026-12-05
**Replaces:** the v0.6 incident response runbook (Grafana, AKS, `kubectl`, Helm), retired with #98

---

## When to use it

- An Azure Monitor alert fires: one of the six SLO burn-rate rules `cb-<env>-slo-<availability|latency>-<fast|medium|slow>-burn`
  ([quality attributes](../architecture/05-quality-attributes.md#burn-rate-alerts)), or the availability test
  `cb-<env>-webtest-bff` fails.
- Someone reports that the demo is broken, slow or showing stale data, and you do not know yet which runbook applies.
- Locally: a resource in the Aspire dashboard is not `Running` and `Healthy`, the SPA shows errors, or a test run
  against the stack fails for reasons that are not the test's.

Start here, classify, run [the first ten minutes](#the-first-ten-minutes), then move to the specific runbook
([index](README.md#alert-or-symptom-to-runbook)).

## Severity

CareBridge is a portfolio demo with one maintainer and no on-call rotation. The severities still matter: they decide
what you drop, and the post-incident review is mandatory for SEV1 and SEV2.

| Severity | Definition | Typical trigger | Respond |
|---|---|---|---|
| **SEV1** | A core workflow is broken for everyone: sign-in, the case list, observations not stored, alerts not raised, or **data loss** (events lost, audit chain `broken`) | `availability-fast-burn` (severity 1); BFF or `monitoring` down; PostgreSQL or the broker unreachable | At once during demo hours |
| **SEV2** | One context degraded; work delayed but not lost (a backlog, a read model stale, a circuit open) | `latency-fast-burn`, any `medium-burn`; one context failing; dead letters growing | Within the hour |
| **SEV3** | Minor or slow-burning; no user-visible workflow broken | `slow-burn` (severity 3, a ticket); a few dead letters; a noisy warning | Next working day |

When in doubt, pick the higher one and lower it later. Data loss is always SEV1, even if nobody noticed yet.

## The first ten minutes

1. **Note the start.** The UTC time of the alert or the first report, and who noticed. Open an incident record (a
   GitHub issue, template *bug report*, labels `priority:P0` for SEV1, `priority:P1` for SEV2, plus the `ctx:` label
   once you know the context). No PHI, no secrets in it.
2. **Which service, since when?** Locally: `aspire describe` and the dashboard's **Resources** page. Azure: the
   workbook **CareBridge operations (cb-&lt;env&gt;)**, *RED per service*, and the [RED query](#azure-only) below.
3. **Was anything changed?** A deployment (GitHub Actions, *Deploy* runs; `az containerapp revision list`), a
   configuration change, a rule file, a local branch switch. If the trouble started with a deployment, go to
   [deployment rollback](deployment-rollback.md) now: rolling back is cheaper than diagnosing.
4. **Is it the platform?** Azure: [Azure status](https://azure.status.microsoft) and Service Health for the region,
   the PostgreSQL server's state (stopped by the [stop schedule](../deployment/azure.md#cost-guardrails-97)?). Locally:
   Docker running, `docker ps` shows the `postgres`, emulator and Keycloak containers.
5. **Is data at risk?** Dead letters (`messaging-dead-letters` health check, the gauge; in Azure also the two
   dead-letter alerts, which miss a context's table while it is scaled to zero), a growing backlog, the audit
   chain. Anything that can lose events raises the severity.
6. **Pick the runbook** from the [index](README.md#alert-or-symptom-to-runbook) and follow it. Post the first update
   ([template](#communication)).

## Toolbox

### Local

Run from the repository root while the AppHost runs (`aspire run` in a terminal, or `aspire start` in the
background). These commands were run against the local stack in the [game day](game-days/2026-12-05-insights-database-unavailable.md)
(`--follow` variants aside); the dead-letter tool in #92 ([its verification](dead-letter-replay.md#verification)).

| Question | Command |
|---|---|
| Is the AppHost up, and where is the dashboard? | `aspire ps` (the AppHost and its dashboard URL; the URL carries a login token: do not paste it into the record) |
| State and health of the services | `aspire describe --format Json \| jq -r '.resources[] \| select(.resourceType == "Project" or .resourceType == "Container") \| "\(.displayName) \(.state) \(.healthStatus)"'`; the plain `aspire describe` table also lists the 70-odd topics and subscriptions |
| Why is one resource unhealthy, and its URL? | `aspire describe <resource> --format Json \| jq '.resources[0] \| {state, healthStatus, healthReports, urls}'` |
| What did a service print? | `aspire logs <resource> --tail 100` (console output), `aspire logs <resource> --follow` |
| Warnings and errors, structured | `aspire otel logs <resource> --severity Warning -n 50`; `--search "<text>"` filters on the message, the attributes and the exception. The table shows times in your local time zone and leaves out the exception: `--format Json \| jq -r '.[0].exception'` shows it (the JSON has no timestamps) |
| Failing requests and their traces | `aspire otel traces <resource> --has-error true -n 20`; one trace: `aspire otel traces --trace-id <id> --format Json` |
| Spans of one service (latency) | `aspire otel spans <resource> -n 100 --format Json` |
| Wait for recovery | `aspire wait <resource> --status healthy --timeout 300` |
| Restart one service | `aspire resource <resource> restart` (also `stop`, `start`) |
| Keep the evidence | `aspire export -o incident-<yyyymmdd-hhmm>.zip` (resources, console and structured logs, traces) |
| Metrics (`carebridge.*`, `Wolverine`, `CareBridge.Messaging`) | The dashboard's **Metrics** page: `aspire otel` covers logs, spans and traces, not metrics |
| A context's database | `docker exec -it "$(docker ps -q --filter name=postgres- \| head -1)" sh -c 'PGPASSWORD="$POSTGRES_PASSWORD" psql -U postgres -d <database>'`: databases `care_management`, `monitoring`, `coordination`, `notifications`, `audit`, `insights`, `bff`. The server wants a password even on the container's socket; this takes it from the container's own environment, so it is never typed or printed. The non-interactive form `q <database> "<sql>"` is in [service degradation](service-degradation.md#a-contexts-database-is-unavailable). Read-only queries, unless a runbook says otherwise |
| Dead letters of a context | The [dead-letter tool](dead-letter-replay.md#the-tool): `dotnet run --project tools/DeadLetters -- list` |
| The broker | The emulator has no management API or portal: the consumers' inboxes, their logs and the dead-letter gauge are the evidence. Its container: `docker ps --filter name=messaging` |
| Readiness of one service | `curl -s <url>/health/ready` with the service's URL from `aspire describe <resource> --format Json`: `Healthy`, `Degraded` or `Unhealthy`, never check names (the dashboard shows the checks) |

### Azure only

Documented, not exercised: CareBridge is not deployed. Sign in with your own account (`az login`) with Reader on
the resource group, Contributor to act; the `containerapp` extension is needed (`az extension add --name containerapp`).

```bash
rg=cb-<env>-rg
az containerapp list -g "$rg" --query "[].{app:name, running:properties.runningStatus, latest:properties.latestRevisionName}" -o table
az containerapp revision list -n <app> -g "$rg" --query "[].{revision:name, active:properties.active, traffic:properties.trafficWeight, health:properties.healthState, replicas:properties.replicas, created:properties.createdTime}" -o table
az containerapp replica list -n <app> -g "$rg" -o table
az containerapp logs show -n <app> -g "$rg" --type console --tail 100      # the app's stdout
az containerapp logs show -n <app> -g "$rg" --type system --tail 50        # platform events: crashes, probes, scaling
az monitor activity-log list -g "$rg" --offset 2h --query "[].{time:eventTimestamp, operation:operationName.localizedValue, status:status.value, caller:caller}" -o table
az postgres flexible-server list -g "$rg" --query "[].{server:name, state:state}" -o table
```

Log Analytics: the workspace `cb-<env>-log` holds Application Insights' tables ([how the signals land](../architecture/observability.md#how-the-signals-land-in-the-workspace)).
Run KQL in the portal (Logs) or with `az monitor log-analytics query -w <workspace-id> --analytics-query '<KQL>'`
(`<workspace-id>` is `az monitor log-analytics workspace show -g "$rg" -n cb-<env>-log --query customerId -o tsv`).

```kusto
// RED per service, last hour: rate, 5xx, p95 (the services' server spans)
AppRequests
| where TimeGenerated > ago(1h)
| summarize Requests = sum(ItemCount), Failed = sumif(ItemCount, toint(ResultCode) >= 500),
    P95Ms = percentile(DurationMs, 95) by AppRoleName
| extend FailedPct = round(100.0 * Failed / Requests, 2)
| order by FailedPct desc
```

```kusto
// What is failing: exceptions and error logs per service
union
  (AppExceptions | where TimeGenerated > ago(1h) | summarize Count = sum(ItemCount) by AppRoleName, What = ExceptionType),
  (AppTraces | where TimeGenerated > ago(1h) and SeverityLevel >= 3 | summarize Count = sum(ItemCount) by AppRoleName, What = substring(Message, 0, 120))
| order by Count desc
```

```kusto
// Failed dependency calls (PostgreSQL, Service Bus, HTTP between the BFF and the contexts)
AppDependencies
| where TimeGenerated > ago(1h) and Success == false
| summarize Count = sum(ItemCount) by AppRoleName, Type, Target, ResultCode
| order by Count desc
```

The SLO alert's own query is in [`infra/azure/slo-alerts/slo-alerts.bicep`](../../infra/azure/slo-alerts/slo-alerts.bicep);
the alert e-mail links to its results. The workbook's *SLOs* section shows the remaining error budget.

## Communication

Post an update when the incident opens, at every change of status, and at least every 30 minutes for SEV1 (60 for
SEV2). For a portfolio demo the audience is whoever is looking at it: a comment on the incident issue, and a line in
the README's status if the public demo is down for long.

```text
Incident update: SEV<1|2|3> <service or context>
Status:        Investigating | Identified | Mitigating | Monitoring | Resolved
Started:       <yyyy-mm-dd hh:mm> UTC (detected <hh:mm> by <alert/report>)
Impact:        <what users see; what is delayed; whether any data is at risk>
Cause:         <known, suspected, or under investigation>
Actions:       <what was done, with times>
Next update:   <hh:mm> UTC
```

## Escalation

| When | To |
|---|---|
| A SEV1 not mitigated within 30 minutes, or a SEV2 within 2 hours | The maintainer, if you are not them: the repository owner, on the incident issue |
| The platform is at fault (region incident, PostgreSQL or Service Bus unavailable, Container Apps not scheduling) | Azure support for the subscription; meanwhile scale down to stop burning budget ([teardown](../deployment/azure.md#tear-down) if it lasts) |
| Sign-in fails for everyone in Azure | Microsoft Entra External ID: the tenant's sign-in logs; [identity](../architecture/identity.md) |
| Possible data exposure or tampering (audit chain `broken`, PHI in a log, a leaked secret) | Treat as a security incident: [SECURITY.md](../../SECURITY.md) and the [threat model](../security/threat-model.md); rotate what leaked first |

## After the incident

For every SEV1 and SEV2, within two working days, a blameless review in the incident issue:

1. **Timeline** (UTC): start, detection, each action, mitigation, recovery, close.
2. **Detection**: which signal found it, how long after the start; which signal should have and did not.
3. **Cause**: the chain of events, not a person.
4. **Impact**: users and requests affected, the error budget spent (workbook, *SLOs*), events delayed, **events lost**
   (must be 0, or explained).
5. **What went well, what did not**, including where a runbook was wrong or missing.
6. **Action items**, each an issue with an owner and the label of its area; fix the runbook in the same week.

A game day record ([template](game-days/TEMPLATE.md)) has the same shape; use it for real incidents too.
