import { budgets } from "../budgets.js";
import { config } from "./config.js";

/**
 * The end-of-test summary (handleSummary): results/summary.json, k6's own data for trends, and results/summary.md, a
 * table of every budget with its measured value, which CI appends to the job summary. Both are uploaded as artifacts.
 */

function format(value, unit) {
  if (value === undefined || value === null || Number.isNaN(value)) {
    return "–";
  }
  switch (unit) {
    case "ms":
      return value >= 10_000
        ? `${(value / 1000).toFixed(1)} s`
        : `${value.toFixed(0)} ms`;
    case "ratio":
      return `${(value * 100).toFixed(2)} %`;
    default:
      return `${Math.round(value)} ${unit}`;
  }
}

function thresholdResults(data, budget) {
  const results = [];
  for (const [metric, expressions] of Object.entries(budget.thresholds)) {
    for (const expression of expressions) {
      const ok = data.metrics[metric]?.thresholds?.[expression]?.ok;
      results.push({ metric, expression, ok: ok === true });
    }
  }
  return results;
}

function trendRow(data, label, metric) {
  const values = data.metrics[metric]?.values;
  if (values === undefined) {
    return `| ${label} | – | – | – | – | – |`;
  }
  return `| ${label} | ${format(values.med, "ms")} | ${format(values["p(95)"], "ms")} | ${format(values["p(99)"], "ms")} | ${format(values.max, "ms")} | ${values.count ?? "–"} |`;
}

function markdown(data) {
  const lines = [];
  const measuredSeconds = config.durationSeconds;
  const stored =
    data.metrics["observations_stored{budget:ingestion}"]?.values?.count ?? 0;
  const allOk = budgets.every((budget) =>
    thresholdResults(data, budget).every((result) => result.ok),
  );

  lines.push(`## Performance budgets: ${allOk ? "all met" : "NOT met"}`);
  lines.push("");
  lines.push(
    `Environment: ${config.environment}. Measured for ${measuredSeconds} s after a ${config.warmupSeconds} s warm-up, ` +
      `all scenarios at once against the whole AppHost. Budgets: docs/architecture/05-quality-attributes.md.`,
  );
  lines.push("");
  lines.push("| Budget | Measured | Thresholds | Result |");
  lines.push("|---|---|---|---|");
  for (const budget of budgets) {
    const results = thresholdResults(data, budget);
    const measured = budget.measured
      .map((item) =>
        format(data.metrics[item.metric]?.values?.[item.stat], item.unit),
      )
      .join(", ");
    const expressions = results
      .map((result) => `\`${result.metric}: ${result.expression}\``)
      .join("<br>");
    const ok = results.every((result) => result.ok);
    lines.push(
      `| ${budget.title} | ${measured} | ${expressions} | ${ok ? "pass" : "**FAIL**"} |`,
    );
  }
  lines.push("");
  lines.push(
    `Ingestion: ${stored} observations stored in ${measuredSeconds} s, ` +
      `${(stored / measuredSeconds).toFixed(1)} observations/s (target ${config.observationsPerSecond}).`,
  );
  lines.push("");
  lines.push(
    "### Latency breakdown (client side, through the BFF where it applies)",
  );
  lines.push("");
  lines.push("| Request | median | p95 | p99 | max | requests |");
  lines.push("|---|---|---|---|---|---|");
  lines.push(
    trendRow(
      data,
      "Observation batch (monitoring, device token)",
      "http_req_duration{budget:ingestion}",
    ),
  );
  lines.push(
    trendRow(
      data,
      "Case list (care-management)",
      "http_req_duration{budget:case-list}",
    ),
  );
  lines.push(
    trendRow(
      data,
      "Dashboard: key figures",
      "http_req_duration{budget:dashboard,name:insights.dashboard}",
    ),
  );
  lines.push(
    trendRow(
      data,
      "Dashboard: alert-stats",
      "http_req_duration{budget:dashboard,name:insights.alert-stats}",
    ),
  );
  lines.push(
    trendRow(
      data,
      "Dashboard: task-sla",
      "http_req_duration{budget:dashboard,name:insights.task-sla}",
    ),
  );
  lines.push(
    trendRow(
      data,
      "Dashboard: workload",
      "http_req_duration{budget:dashboard,name:insights.workload}",
    ),
  );
  lines.push(
    trendRow(data, "Abnormal reading → alert raised", "alert_raised_latency"),
  );
  lines.push(
    trendRow(
      data,
      "Abnormal reading → alert on the insights timeline (reported)",
      "insights_timeline_latency",
    ),
  );
  lines.push("");
  return lines.join("\n");
}

export function summarize(data) {
  // setup() returned the personas' session cookies: they stay out of the files (they die with the run anyway).
  const { setup_data: _omitted, ...kept } = data;
  const report = markdown(data);
  return {
    stdout: `${report}\n`,
    [`${config.resultsDirectory}/summary.md`]: `${report}\n`,
    [`${config.resultsDirectory}/summary.json`]: JSON.stringify(kept, null, 2),
  };
}
