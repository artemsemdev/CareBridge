# Quality Attributes

**Document type:** Architecture: quality attributes
**Status:** Living document
**Last updated:** 2026-12-05

How CareBridge v2 states and checks its quality attributes. Each section is self-contained.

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
  shows them; see [observability](observability.md#slislo-suggestions).

### Where the data comes from

Every container app (the BFF and the six context APIs) exports its OpenTelemetry logs, metrics and traces with the
Azure Monitor exporter in ServiceDefaults when the AppHost has given it `APPLICATIONINSIGHTS_CONNECTION_STRING`, which
it does only when published. The BFF's server spans become `AppRequests` rows with `AppRoleName == "bff"` in the Log
Analytics workspace behind Application Insights; the standard availability test writes `AppAvailabilityResults`.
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
| Workbook | No charge | $0 |
| **Total** | | **$11.57** |

The telemetry itself is ingested into the environment's Log Analytics workspace, under its daily cap
(`AzureLandingZone:LogDailyCapGb`, 0.5 GB). If the cap is reached, ingestion stops until the next day and the SLO
queries see no events; the minimum event counts then keep the alerts quiet rather than firing on missing data.
