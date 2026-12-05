/**
 * The run's settings, from environment variables (README.md, "Environment variables"). `run.ts` sets every one of them
 * when it starts the AppHost; set them by hand to point k6 at a stack you started yourself.
 */

function text(name, fallback) {
  const value = (__ENV[name] ?? "").trim();
  return value === "" ? fallback : value;
}

function required(name) {
  const value = text(name, "");
  if (value === "") {
    throw new Error(
      `${name} is not set. run.ts sets it when it starts the AppHost; see tests/performance/README.md.`,
    );
  }
  return value;
}

function positiveNumber(name, fallback) {
  const value = Number(text(name, String(fallback)));
  if (!Number.isFinite(value) || value <= 0) {
    throw new Error(`${name} must be a positive number, not "${__ENV[name]}".`);
  }
  return value;
}

/** A k6 duration (`90s`, `3m`) in seconds. */
function durationSeconds(name, fallback) {
  const value = text(name, fallback);
  const match = /^(\d+)(s|m)$/.exec(value);
  if (match === null) {
    throw new Error(
      `${name} must be a duration in seconds or minutes, such as 90s or 3m, not "${value}".`,
    );
  }
  return Number(match[1]) * (match[2] === "m" ? 60 : 1);
}

const trimSlash = (url) => url.replace(/\/+$/, "");

export const config = {
  /** The BFF's origin: the case list and the dashboard are read through it, as the SPA reads them. */
  baseUrl: trimSlash(text("PERF_BASE_URL", "https://localhost:7100")),
  /** The monitoring API, called directly like the device simulator does (not through the BFF). */
  monitoringUrl: trimSlash(required("PERF_MONITORING_URL")),
  /** Keycloak's origin; the realm is `carebridge`. */
  keycloakUrl: trimSlash(required("PERF_KEYCLOAK_URL")),
  /** The secret of the realm's `carebridge-device-simulator` client (client credentials, role Observations.Ingest). */
  deviceClientSecret: required("PERF_DEVICE_CLIENT_SECRET"),
  /** Cora, the care coordinator: seeds the cases, reads the case list and polls the probes' alerts. */
  coraPassword: required("PERF_PASSWORD_CORA"),
  /** Omar, the operations manager: reads the dashboard, his landing screen. */
  omarPassword: required("PERF_PASSWORD_OMAR"),

  /** How long the budgets are measured, after the warm-up. */
  durationSeconds: durationSeconds("PERF_DURATION", "3m"),
  /** The warm-up before it: ingestion ramps up to its rate and the reads run, but nothing counts against a budget. */
  warmupSeconds: durationSeconds("PERF_WARMUP", "30s"),

  /** Observations per second during the measured phase (#91: 200 sustained). */
  observationsPerSecond: positiveNumber("PERF_OBSERVATIONS_PER_SECOND", 200),
  /** Readings per batch request: five patients with four vital signs each, as a home-monitoring gateway sends them. */
  batchSize: positiveNumber("PERF_BATCH_SIZE", 20),
  /** Case list reads per second (Cora's team at their caseload). */
  caseListPerSecond: positiveNumber("PERF_CASE_LIST_PER_SECOND", 10),
  /** Dashboard views per second; each view makes the four reads the SPA's dashboard makes. */
  dashboardViewsPerSecond: positiveNumber("PERF_DASHBOARD_VIEWS_PER_SECOND", 2),
  /** Seconds between two alert probes (an abnormal reading whose alert is awaited). */
  probeIntervalSeconds: positiveNumber("PERF_PROBE_INTERVAL_SECONDS", 10),

  /** Cases opened in setup: the ingestion's patients, the probes' own cases and the rest of the caseload. */
  ingestionCases: positiveNumber("PERF_INGESTION_CASES", 50),
  fillerCases: positiveNumber("PERF_FILLER_CASES", 150),

  /**
   * A W3C trace id (32 hex digits) for the first alert probe: run.ts exports that trace from the dashboard afterwards
   * (the reading through monitoring, its rule evaluation, alert-raised and its consumers).
   */
  traceId: text("PERF_TRACE_ID", ""),
  /** Where handleSummary writes summary.json and summary.md. */
  resultsDirectory: trimSlash(text("PERF_RESULTS_DIR", "results")),
  /** A one-line description of the machine, for the summary ("GitHub-hosted ubuntu-latest, 4 vCPU"). */
  environment: text("PERF_ENVIRONMENT", "unspecified machine"),
};

/** How many alert probes the measured phase makes, so setup opens a case for each. */
export const probeCount =
  Math.ceil(config.durationSeconds / config.probeIntervalSeconds) + 1;
