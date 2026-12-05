import { config } from "./lib/config.js";

/**
 * The performance budgets as k6 thresholds: a failed threshold fails the run (exit code 99). The canonical list, with
 * the environment the numbers hold for, is docs/architecture/05-quality-attributes.md; change both together.
 *
 * Only the measured phase counts: its requests carry the tag `budget`, the warm-up's do not.
 */

/** The observations the measured phase must store: 99 % of the target rate over its duration. */
const expectedObservations = Math.floor(
  config.observationsPerSecond * config.durationSeconds * 0.99,
);

export const budgets = [
  {
    id: "ingestion-throughput",
    title: `Observation batch ingestion: ${config.observationsPerSecond} observations/s sustained`,
    thresholds: {
      // Every batch the arrival rate asked for was sent: k6 drops an iteration when no VU is free, which happens only
      // when the API answers too slowly to keep up.
      "dropped_iterations{scenario:observation_ingestion}": ["count==0"],
      [`observations_stored{budget:ingestion}`]: [
        `count>=${expectedObservations}`,
      ],
    },
    measured: [
      {
        metric: "observations_stored{budget:ingestion}",
        stat: "count",
        unit: "observations",
      },
    ],
  },
  {
    id: "ingestion-errors",
    title: "Observation batch ingestion: error rate < 1 %",
    thresholds: { "http_req_failed{budget:ingestion}": ["rate<0.01"] },
    measured: [
      {
        metric: "http_req_failed{budget:ingestion}",
        stat: "rate",
        unit: "ratio",
      },
    ],
  },
  {
    id: "ingestion-ack",
    title: "Observation ingestion acknowledgment: p95 < 200 ms",
    thresholds: { "http_req_duration{budget:ingestion}": ["p(95)<200"] },
    measured: [
      {
        metric: "http_req_duration{budget:ingestion}",
        stat: "p(95)",
        unit: "ms",
      },
    ],
  },
  {
    id: "dashboard",
    title:
      "Dashboard read (the four insights reads of the dashboard screen): p95 < 300 ms",
    thresholds: {
      "http_req_duration{budget:dashboard}": ["p(95)<300"],
      "http_req_failed{budget:dashboard}": ["rate<0.01"],
    },
    measured: [
      {
        metric: "http_req_duration{budget:dashboard}",
        stat: "p(95)",
        unit: "ms",
      },
      {
        metric: "http_req_failed{budget:dashboard}",
        stat: "rate",
        unit: "ratio",
      },
    ],
  },
  {
    id: "case-list",
    title: "Case list (first page, 25 cases): p95 < 200 ms",
    thresholds: {
      "http_req_duration{budget:case-list}": ["p(95)<200"],
      "http_req_failed{budget:case-list}": ["rate<0.01"],
    },
    measured: [
      {
        metric: "http_req_duration{budget:case-list}",
        stat: "p(95)",
        unit: "ms",
      },
      {
        metric: "http_req_failed{budget:case-list}",
        stat: "rate",
        unit: "ratio",
      },
    ],
  },
  {
    id: "alert-latency",
    title:
      "Abnormal observation → alert raised: p95 < 30 s, every probe alerts",
    thresholds: {
      // min>=0 is not a budget but the probe's own check (#286): its alert cannot be raised before its reading was sent,
      // so a negative latency means the probe matched another alert, and the run fails rather than report it.
      alert_raised_latency: ["p(95)<30000", "min>=0"],
      alert_raised: ["rate==1"],
    },
    measured: [
      { metric: "alert_raised_latency", stat: "p(95)", unit: "ms" },
      { metric: "alert_raised", stat: "rate", unit: "ratio" },
    ],
  },
];

/** Every budget's thresholds, for `options.thresholds`. */
export function thresholds() {
  return Object.assign({}, ...budgets.map((budget) => budget.thresholds));
}
