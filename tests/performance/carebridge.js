/**
 * CareBridge's performance budgets under load (#91, test strategy layer 14): one k6 run, several scenarios at once
 * against the whole stack, so each budget is measured while the others put their load on the same machine.
 *
 * - observation_ingestion: monitoring's batch API, called as the device feed calls it (client credentials), at
 *   PERF_OBSERVATIONS_PER_SECOND (200) in batches of PERF_BATCH_SIZE (20).
 * - case_list: Cora's first page of the case list through the BFF, as the SPA asks for it.
 * - dashboard: Omar's dashboard screen through the BFF: its four insights reads at once.
 * - alert_latency: every PERF_PROBE_INTERVAL_SECONDS, an abnormal reading for a case of its own, then the time until
 *   monitoring has raised its alert, and until insights' timeline shows it (through Service Bus).
 *
 * A warm-up comes first (PERF_WARMUP): ingestion ramps up to its rate and the reads run, untagged, so JIT compilation,
 * connection pools and caches do not count against the budgets. Budgets: budgets.js. Run it with run.ts.
 */
import http from "k6/http";
import exec from "k6/execution";
import { check, fail, sleep } from "k6";
import { Counter, Rate, Trend } from "k6/metrics";
import { asPersona, deviceAccessToken, signIn } from "./lib/auth.js";
import { config, probeCount } from "./lib/config.js";
import {
  abnormalReading,
  caseIntake,
  readingBatch,
  spanId,
} from "./lib/synthetic.js";
import { thresholds } from "./budgets.js";
import { summarize } from "./lib/summary.js";

const observationsStored = new Counter("observations_stored");
const alertRaisedLatency = new Trend("alert_raised_latency", true);
const alertRaised = new Rate("alert_raised");
const timelineLatency = new Trend("insights_timeline_latency", true);

const warmup = `${config.warmupSeconds}s`;
const measured = `${config.durationSeconds}s`;
// Batches per second as "observationsPerSecond batches per batchSize seconds": exact even when it is not an integer.
const batchRate = {
  rate: config.observationsPerSecond,
  timeUnit: `${config.batchSize}s`,
};

/** The user agent of the measured phase: run.ts picks the services' server spans of these requests by it. */
export const measuredUserAgent = "carebridge-perf/measured";

export const options = {
  // The BFF serves the ASP.NET Core development certificate on localhost; nothing here leaves the machine.
  insecureSkipTLSVerify: true,
  setupTimeout: "5m",
  summaryTrendStats: [
    "avg",
    "min",
    "med",
    "p(90)",
    "p(95)",
    "p(99)",
    "max",
    "count",
  ],
  scenarios: {
    observation_ingestion_warmup: {
      executor: "ramping-arrival-rate",
      exec: "ingestObservations",
      startRate: config.batchSize, // one batch a second
      timeUnit: batchRate.timeUnit,
      stages: [{ target: batchRate.rate, duration: warmup }],
      preAllocatedVUs: 10,
      maxVUs: 50,
    },
    reads_warmup: {
      executor: "constant-arrival-rate",
      exec: "warmUpReads",
      rate: 2,
      timeUnit: "1s",
      duration: warmup,
      preAllocatedVUs: 5,
      maxVUs: 20,
    },
    observation_ingestion: {
      executor: "constant-arrival-rate",
      exec: "ingestObservations",
      ...batchRate,
      duration: measured,
      startTime: warmup,
      preAllocatedVUs: 20,
      maxVUs: 100,
    },
    case_list: {
      executor: "constant-arrival-rate",
      exec: "readCaseList",
      rate: config.caseListPerSecond,
      timeUnit: "1s",
      duration: measured,
      startTime: warmup,
      preAllocatedVUs: 10,
      maxVUs: 50,
    },
    dashboard: {
      executor: "constant-arrival-rate",
      exec: "readDashboard",
      rate: config.dashboardViewsPerSecond,
      timeUnit: "1s",
      duration: measured,
      startTime: warmup,
      preAllocatedVUs: 5,
      maxVUs: 30,
    },
    alert_latency: {
      executor: "constant-arrival-rate",
      exec: "probeAlert",
      rate: 1,
      timeUnit: `${config.probeIntervalSeconds}s`,
      duration: measured,
      startTime: warmup,
      // A probe waits up to a minute for its alert and its timeline entry.
      preAllocatedVUs: Math.ceil(120 / config.probeIntervalSeconds),
      maxVUs: Math.ceil(120 / config.probeIntervalSeconds) + 4,
      gracefulStop: "90s",
    },
  },
  thresholds: {
    ...thresholds(),
    // Reported, not budgets: a threshold that always holds makes k6 keep the sub-metric for the summary.
    "http_req_duration{budget:dashboard,name:insights.dashboard}": ["max>=0"],
    "http_req_duration{budget:dashboard,name:insights.alert-stats}": ["max>=0"],
    "http_req_duration{budget:dashboard,name:insights.task-sla}": ["max>=0"],
    "http_req_duration{budget:dashboard,name:insights.workload}": ["max>=0"],
    insights_timeline_latency: ["max>=0"],
  },
};

const isMeasured = () => !exec.scenario.name.endsWith("_warmup");

/** Request tags: the request's name, and in the measured phase the budget it counts against. */
function tags(name, budget) {
  return isMeasured() ? { name, budget } : { name };
}

function userAgent() {
  return {
    "User-Agent": isMeasured() ? measuredUserAgent : "carebridge-perf/warmup",
  };
}

/**
 * Signs Cora and Omar in through the BFF and opens the run's cases as Cora: the patients whose readings the ingestion
 * sends, one case per alert probe, and a caseload around them for the case list.
 */
export function setup() {
  const cora = signIn("cora", config.coraPassword);
  const omar = signIn("omar", config.omarPassword);

  const total = config.ingestionCases + probeCount + config.fillerCases;
  const caseIds = [];
  const parallel = 10;
  while (caseIds.length < total) {
    const requests = [];
    for (let i = 0; i < Math.min(parallel, total - caseIds.length); i++) {
      requests.push({
        method: "POST",
        url: `${config.baseUrl}/api/care-management/v1/cases`,
        body: JSON.stringify(caseIntake()),
        params: asPersona(
          cora,
          { name: "seed.open-case" },
          {
            "Content-Type": "application/json",
            "Idempotency-Key": crypto.randomUUID(),
          },
        ),
      });
    }
    for (const response of http.batch(requests)) {
      if (response.status !== 201) {
        fail(`Opening a case answered ${response.status}: ${response.body}`);
      }
      caseIds.push(response.json("id"));
    }
  }

  console.log(
    `setup: Cora and Omar signed in; ${caseIds.length} cases opened (${probeCount} for the alert probes).`,
  );
  return {
    cora,
    omar,
    ingestionCaseIds: caseIds.slice(0, config.ingestionCases),
    probeCaseIds: caseIds.slice(
      config.ingestionCases,
      config.ingestionCases + probeCount,
    ),
  };
}

function postBatch(body, name, budget, extraHeaders = {}) {
  return http.post(
    `${config.monitoringUrl}/api/v1/observations:batch`,
    JSON.stringify(body),
    {
      headers: {
        Authorization: `Bearer ${deviceAccessToken()}`,
        "Content-Type": "application/json",
        "Idempotency-Key": crypto.randomUUID(),
        ...userAgent(),
        ...extraHeaders,
      },
      tags: tags(name, budget),
    },
  );
}

/** One gateway call: a batch of readings for patients of the ingestion's cases. */
export function ingestObservations(data) {
  const batch = readingBatch(data.ingestionCaseIds, config.batchSize);
  const response = postBatch(
    batch,
    "monitoring.observations-batch",
    "ingestion",
  );
  if (check(response, { "batch stored (200)": (r) => r.status === 200 })) {
    observationsStored.add(
      batch.items.length,
      isMeasured() ? { budget: "ingestion" } : {},
    );
  }
}

/** The case list's first page, as the SPA's case list asks for it (default sort, 25 cases). */
export function readCaseList(data) {
  const response = http.get(
    `${config.baseUrl}/api/care-management/v1/cases?pageSize=25`,
    asPersona(
      data.cora,
      tags("care-management.cases", "case-list"),
      userAgent(),
    ),
  );
  check(response, { "case list read (200)": (r) => r.status === 200 });
}

/** UTC date `days` before today. */
function utcDate(days) {
  return new Date(Date.now() - days * 24 * 60 * 60 * 1000)
    .toISOString()
    .slice(0, 10);
}

/** The dashboard screen: its key figures, the two charts over 30 days and the workload, at once like the SPA. */
export function readDashboard(data) {
  const range = `from=${utcDate(29)}&to=${utcDate(0)}`;
  const read = (path, name) => ({
    method: "GET",
    url: `${config.baseUrl}/api/insights/v1/insights/${path}`,
    params: asPersona(data.omar, tags(name, "dashboard"), userAgent()),
  });
  const responses = http.batch([
    read("dashboard", "insights.dashboard"),
    read(`alert-stats?${range}`, "insights.alert-stats"),
    read(`task-sla?${range}`, "insights.task-sla"),
    read("workload", "insights.workload"),
  ]);
  check(responses, {
    "dashboard read (4 × 200)": (all) => all.every((r) => r.status === 200),
  });
}

/** The warm-up of the reads: both screens at a low rate, untagged. */
export function warmUpReads(data) {
  readCaseList(data);
  readDashboard(data);
}

/** Polls `read` once a second until it returns a value, for at most `seconds`; null on timeout. */
function poll(seconds, read) {
  const deadline = Date.now() + seconds * 1000;
  while (Date.now() < deadline) {
    const value = read();
    if (value !== null && value !== undefined) {
      return value;
    }
    sleep(1);
  }
  return null;
}

/** The rule the probe's reading crosses (synthetic.js, abnormalReading). */
const probeRuleId = "threshold.heart-rate";

/** An API instant as epoch milliseconds: the API's instants have microseconds, Date.parse takes milliseconds at most. */
function instant(text) {
  return Date.parse(text.replace(/(\.\d{3})\d+/, "$1"));
}

/**
 * An alert probe: an abnormal heart rate for the probe's own case (one case per probe, so de-duplication never
 * merges two probes), then the time until monitoring has raised the alert (its `raisedAt`, the rule evaluation on the
 * durable local queue) and until insights' timeline lists it (alert-raised through the outbox and Service Bus).
 *
 * The probe waits for its own alert, not the case's first: setup discharges the probe cases up to 20 days back, so
 * monitoring may already have raised missed-milestone alerts for them (#286). It matches the threshold alert of the
 * heart-rate rule whose observation is the probe's reading (the batch response's id), and then the timeline's
 * `alert-raised` entry of that alert's id. The latency is `raisedAt` minus the time the reading was sent, both on this
 * machine's clock, unclamped: a negative value means the probe measured something else, and the threshold
 * `alert_raised_latency: min>=0` (budgets.js) fails the run.
 */
export function probeAlert(data) {
  const index = exec.scenario.iterationInTest;
  const caseId = data.probeCaseIds[index];
  if (caseId === undefined) {
    return; // More probes than cases: only when the scheduler runs one extra at the end.
  }

  // The first probe carries the trace id run.ts exports the waterfall of (docs/architecture/traces).
  const traceHeaders =
    index === 0 && config.traceId !== ""
      ? { traceparent: `00-${config.traceId}-${spanId()}-01` }
      : {};
  const sentAt = Date.now();
  const response = postBatch(
    abnormalReading(caseId),
    "monitoring.observations-batch.probe",
    "probe",
    traceHeaders,
  );
  if (
    !check(response, { "probe reading stored (200)": (r) => r.status === 200 })
  ) {
    alertRaised.add(false);
    return;
  }
  const observationId = response.json("items.0.id");

  const alert = poll(60, () => {
    const alerts = http.get(
      `${config.baseUrl}/api/monitoring/v1/alerts?caseId=${caseId}&type=threshold&pageSize=100`,
      asPersona(data.cora, { name: "monitoring.alerts.probe" }, userAgent()),
    );
    if (alerts.status !== 200) {
      return null;
    }
    return alerts
      .json("items")
      .find(
        (item) =>
          item.ruleId === probeRuleId && item.observationId === observationId,
      );
  });
  alertRaised.add(alert !== null);
  if (alert === null) {
    console.log(
      `probe ${index}: no ${probeRuleId} alert for observation ${observationId} within 60 s`,
    );
    return;
  }
  const raisedAfter = instant(alert.raisedAt) - sentAt;
  alertRaisedLatency.add(raisedAfter);
  check(raisedAfter, {
    "probe alert raised after its reading was sent": (ms) => ms >= 0,
  });

  const entry = poll(60, () => {
    const timeline = http.get(
      `${config.baseUrl}/api/insights/v1/insights/cases/${caseId}/timeline?category=alert&pageSize=100`,
      asPersona(data.cora, { name: "insights.timeline.probe" }, userAgent()),
    );
    if (timeline.status !== 200) {
      return null;
    }
    return timeline
      .json("items")
      .find(
        (item) =>
          item.eventType === "alert-raised" && item.alertId === alert.id,
      );
  });
  const onTimelineAfter = entry === null ? null : Date.now() - sentAt;
  if (onTimelineAfter !== null) {
    timelineLatency.add(onTimelineAfter);
  }
  // One line per probe, to see whether the event delivery falls behind as the run goes on.
  console.log(
    `probe ${index}: alert raised after ${raisedAfter} ms, ${
      onTimelineAfter === null
        ? "not on the insights timeline within 60 s"
        : `on the insights timeline after ${onTimelineAfter} ms`
    }`,
  );
}

export function handleSummary(data) {
  return summarize(data);
}
