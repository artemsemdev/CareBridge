# CareBridge performance tests

k6 scenarios that hold CareBridge to its performance budgets ([#91](https://github.com/artemsemdev/CareBridge/issues/91),
[test strategy](../../docs/testing/test-strategy.md) layer 14, [ADR-019](../../docs/decisions/019-test-strategy-and-quality-gates.md)).
The budgets, and the machine they hold for, are in
[Quality attributes](../../docs/architecture/05-quality-attributes.md); `budgets.js` enforces them as k6 thresholds,
so a missed budget fails the run.

| File | What it is |
|---|---|
| `run.ts` | The runner: starts the AppHost, waits until it is healthy, runs k6, cross-checks the services' server spans, exports a trace, stops the AppHost |
| `carebridge.js` | The k6 script: setup (sign-ins, seeding) and the scenarios |
| `budgets.js` | The budgets as k6 thresholds, and the rows of the summary table |
| `lib/` | Configuration, authentication, synthetic data, the summary |
| `otel.ts` | The server-span cross-check (`aspire otel spans`) |

## Run it

Prerequisites: what `aspire run` needs (.NET SDK, the Aspire CLI, Docker), Node.js 24 or later, and
[k6](https://grafana.com/docs/k6/latest/set-up/install-k6/) v2 (`brew install k6`). The runner uses the E2E harness's
AppHost runner (`tests/e2e/support/apphost.ts`), which needs nothing from `tests/e2e/node_modules`.

```bash
dotnet build CareBridge.slnx -c Release     # the runner starts the built AppHost
node tests/performance/run.ts               # about 6 minutes; results in tests/performance/results
PERF_DURATION=60s node tests/performance/run.ts   # a shorter run while working on the scenarios
```

Stop any other `aspire run` first: the BFF's port (7100) is fixed. CI runs the same command in
[`performance.yml`](../../.github/workflows/performance.yml), on demand and on pull requests that change this folder.

What `run.ts` does:

1. Starts the AppHost like the E2E global setup does: `dotnet run --no-build` in Release, throwaway containers
   (`AppHost:PersistData=false`), every Aspire parameter generated for the run (persona passwords, client secrets) and an
   isolated Aspire secrets file. Without the SPA (`AppHost:IncludeWeb=false`): k6 calls the APIs, and the Vite dev
   server would only take CPU from them. It lifts the BFF's per-user rate limit (`Bff__RateLimiting__PermitLimit`): two
   personas make a whole team's requests here, and the limiter is tested in `tests/Bff.Tests`. The services' PostgreSQL
   pools have the `Maximum Pool Size` they have in Azure (the AppHost sets it in run mode too, #272), so a replica here
   has the same connections as one there.
2. Waits until every context, the BFF and Keycloak are healthy (`aspire describe`), and reads the URLs of the monitoring
   API and Keycloak from it.
3. Runs `k6 run carebridge.js` with those URLs, Cora's and Omar's passwords and the device client's secret in its
   environment. Nothing is written to a file.
4. Exports the trace of the first alert probe and cross-checks k6's latencies with the services' own server spans
   (below), then stops the AppHost and exits with k6's exit code (99: a budget failed).

## Scenarios

All scenarios run at the same time, so each budget is measured while the others load the same machine. A warm-up
(`PERF_WARMUP`, 30 s) comes first: ingestion ramps up to its rate and both screens are read, without counting
against a budget (JIT compilation, connection pools, EF Core's model). Then the measured phase (`PERF_DURATION`, 3 min).

| Scenario | Load | How it calls CareBridge |
|---|---|---|
| `observation_ingestion` | 10 batches of 20 readings a second: **200 observations/s** | `POST /api/v1/observations:batch` on the monitoring API directly, with a client credentials token of the realm's `carebridge-device-simulator` client: the path the device feed uses (tools/DeviceSimulator). Five patients with four vital signs each per batch, all in their normal ranges, so the load raises no alerts. |
| `case_list` | 10 reads a second | Cora (care coordinator) through the BFF: `GET /api/care-management/v1/cases?pageSize=25`, the SPA's first page of the case list. |
| `dashboard` | 2 views a second, 4 reads each | Omar (operations manager) through the BFF: the dashboard screen's four insights reads at once (key figures, alert-stats and task-sla over 30 days, workload). |
| `alert_latency` | one probe every 10 s | An abnormal heart rate (135 /min) for a case of its own, then polls Cora's alert list until monitoring has raised the alert (`raisedAt` minus the time the reading was sent), and the case timeline until insights shows it (through the outbox and Service Bus). The probe waits for its own alert: the `threshold.heart-rate` alert whose `observationId` is the reading's, and that alert's `alert-raised` timeline entry, not the case's first alert (a probe case discharged weeks ago may already have missed-milestone alerts, #286). A negative latency fails the run (`alert_raised_latency: min>=0`). |

**Authentication.** The personas sign in as a browser does: `/bff/login`, Keycloak's login form, the BFF's session
cookie and `X-CSRF: 1` on every call; setup() signs each in once and every VU shares the session. The device feed takes
client credentials tokens, one per VU, renewed a minute before they expire.

**Data.** Synthetic only (ADR-010). setup() opens the run's cases through the BFF as Cora: 50 for the ingestion, one per
alert probe, and 150 more, so the case list pages through a caseload of a few hundred with the demo seed. Patient
references are `PT-5` and nine random digits; the readings are random values inside the rules' normal ranges.

## Results

`tests/performance/results` (gitignored; CI uploads it for 90 days):

| File | Content |
|---|---|
| `summary.md` | The budget table and the latency breakdown; CI adds it to the job summary |
| `summary.json` | k6's end-of-test data (every metric, every threshold) for trends; the session cookies are left out |
| `server-spans.md`, `server-spans.json` | The same requests as the services saw them: p50/p95/p99 of their server spans |
| `error-logs.md`, `error-logs.json`, `warning-logs.json` | Every error and warning the services logged during the run, counted per service and message: the first place to look when a budget fails |
| `probe-trace.json` | The first alert probe's trace (`aspire otel traces`): the reading, its rule evaluation, alert-raised and its consumers |
| `apphost.log`, `aspire.log` | The AppHost's console and every resource's output (secrets masked) |

**Client side and server side.** The budgets are checked on k6's `http_req_duration`: the whole request as the client
sees it, through the BFF for the screens. That includes the BFF hop and the loopback network, so it is stricter than a
server-side number. `otel.ts` reads the server spans of the measured requests (their user agent is
`carebridge-perf/measured`) from the Aspire dashboard and reports their percentiles per service and route, to show
where the time goes. The dashboard keeps a bounded number of traces, so the cross-check is a sample of the measured
phase, and its size is in the table.

**Cross-context latencies measure the Service Bus emulator.** The budgets end before the broker, but the probe's second
number, its alert on the insights timeline, crosses Service Bus, and so does every consumer's work. Locally and on the
runner that is the Service Bus emulator, which (measured on Apple Silicon) throttles its whole namespace somewhere
between 60 and 80 messages a second, sent plus received, while ingestion alone publishes 200 `observation-recorded`
events a second. Above that the
emulator answers `50002 ... is being throttled` (counted in `error-logs.md`), and each throttled client waits 10 s, so
under this load deliveries take tens of seconds and vary from run to run. Read those numbers as the emulator's, not
CareBridge's: the measurements and what they rule out are in
[Quality attributes](../../docs/architecture/05-quality-attributes.md#the-service-bus-emulators-ceiling)
([#287](https://github.com/artemsemdev/CareBridge/issues/287)).

## Environment variables

| Variable | Default | Meaning |
|---|---|---|
| `PERF_DURATION` | `3m` | The measured phase |
| `PERF_WARMUP` | `30s` | The warm-up before it |
| `PERF_OBSERVATIONS_PER_SECOND` | `200` | The ingestion rate |
| `PERF_BATCH_SIZE` | `20` | Readings per batch |
| `PERF_CASE_LIST_PER_SECOND` | `10` | Case list reads per second |
| `PERF_DASHBOARD_VIEWS_PER_SECOND` | `2` | Dashboard views per second (4 reads each) |
| `PERF_PROBE_INTERVAL_SECONDS` | `10` | Seconds between alert probes |
| `PERF_ENVIRONMENT` | `unspecified machine` | The machine, as the summary names it |
| `PERF_BUILD_CONFIGURATION` | `Release` | The AppHost build to run |
| `PERF_STARTUP_TIMEOUT_SECONDS` | `600` | How long run.ts waits for every resource to be healthy |
| `PERF_KEEP_RAW_SPANS` | `false` | `true` also writes every measured server span to `server-spans-<service>.raw.json` |
| `K6`, `ASPIRE_CLI` | `k6`, `aspire` on `PATH` | The CLIs, when they are elsewhere |

`run.ts` sets the rest for k6: `PERF_BASE_URL`, `PERF_MONITORING_URL`, `PERF_KEYCLOAK_URL`,
`PERF_DEVICE_CLIENT_SECRET`, `PERF_PASSWORD_CORA`, `PERF_PASSWORD_OMAR`, `PERF_TRACE_ID` and `PERF_RESULTS_DIR`. To
point k6 at a stack you started yourself with `aspire run`, set them by hand: the URLs from `aspire describe`, the
passwords and the `keycloak-device-simulator-secret` parameter from the AppHost's user secrets, then
`k6 run tests/performance/carebridge.js`.
