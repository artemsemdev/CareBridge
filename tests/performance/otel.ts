import { writeFileSync } from "node:fs";
import path from "node:path";

/**
 * The server-side cross-check: the measured requests as the services themselves timed them. k6 measures each request
 * from the outside (through the BFF for the screens); the services' OpenTelemetry server spans, which the Aspire
 * dashboard collects, say how much of that time each service spent. The measured phase's requests carry the user agent
 * `carebridge-perf/measured`, which the BFF forwards, so their server spans can be picked out in every service.
 *
 * `aspire otel spans --format Json` lists spans as objects with `name`, `kind`, `source` (the resource), `durationMs`,
 * `timestamp` and `attributes` (a map of strings).
 */

const measuredUserAgent = "carebridge-perf/measured";

/** The services whose server spans are reported: the BFF and the contexts the scenarios call. */
const services = ["bff", "monitoring", "care-management", "insights"] as const;

type AspireCli = (args: readonly string[]) => string;
type Log = (message: string) => void;

interface CliSpan {
  name: string;
  durationMs: number;
  attributes?: Record<string, string>;
}

function percentile(sorted: readonly number[], p: number): number {
  const index = Math.min(
    sorted.length - 1,
    Math.max(0, Math.ceil((p / 100) * sorted.length) - 1),
  );
  return sorted[index] ?? Number.NaN;
}

interface RouteStats {
  service: string;
  route: string;
  count: number;
  /** Responses with a 5xx status, or 499 (the client gave up). */
  errors: number;
  p50: number;
  p95: number;
  p99: number;
  max: number;
}

function isError(span: CliSpan): boolean {
  const status = Number.parseInt(
    span.attributes?.["http.response.status_code"] ?? "",
    10,
  );
  return status >= 500 || status === 499;
}

function statsOf(service: string, spans: readonly CliSpan[]): RouteStats[] {
  const byRoute = new Map<string, CliSpan[]>();
  for (const span of spans) {
    byRoute.set(span.name, [...(byRoute.get(span.name) ?? []), span]);
  }
  return [...byRoute.entries()]
    .map(([route, routeSpans]) => {
      const sorted = routeSpans
        .map((span) => span.durationMs)
        .toSorted((a, b) => a - b);
      return {
        service,
        route,
        count: sorted.length,
        errors: routeSpans.filter(isError).length,
        p50: percentile(sorted, 50),
        p95: percentile(sorted, 95),
        p99: percentile(sorted, 99),
        max: sorted.at(-1) ?? Number.NaN,
      };
    })
    .toSorted((a, b) => b.count - a.count);
}

const ms = (value: number) => `${value.toFixed(0)} ms`;

/** Writes results/server-spans.json and results/server-spans.md. */
export function crossCheck(
  aspireCli: AspireCli,
  resultsDirectory: string,
  log: Log,
): void {
  const all: RouteStats[] = [];
  for (const service of services) {
    const output = aspireCli([
      "otel",
      "spans",
      service,
      "--search",
      `kind:server @user_agent.original:"${measuredUserAgent}"`,
      "--format",
      "Json",
      "--limit",
      "100000",
    ]);
    if (process.env.PERF_KEEP_RAW_SPANS === "true") {
      writeFileSync(
        path.join(resultsDirectory, `server-spans-${service}.raw.json`),
        output,
      );
    }
    const spans = (JSON.parse(output) as CliSpan[]).filter(
      (span) =>
        typeof span.name === "string" && typeof span.durationMs === "number",
    );
    all.push(...statsOf(service, spans));
    log(`server spans of ${service}: ${String(spans.length)}`);
  }

  writeFileSync(
    path.join(resultsDirectory, "server-spans.json"),
    JSON.stringify(all, null, 2),
  );
  const lines = [
    "### Server side: the services' own spans of the measured requests",
    "",
    "Server spans (`kind:server`) with the measured phase's user agent, from the Aspire dashboard (`aspire otel spans`).",
    "The dashboard keeps a bounded number of spans, so this is a sample; `count` is its size. A BFF span contains the",
    "context's span of the same request. Errors: 5xx, or 499 when the caller gave up first.",
    "",
    "| Service | Route | count | errors | p50 | p95 | p99 | max |",
    "|---|---|---|---|---|---|---|---|",
    ...all.map(
      (row) =>
        `| ${row.service} | \`${row.route}\` | ${String(row.count)} | ${String(row.errors)} | ${ms(row.p50)} | ${ms(row.p95)} | ${ms(row.p99)} | ${ms(row.max)} |`,
    ),
    "",
  ];
  writeFileSync(
    path.join(resultsDirectory, "server-spans.md"),
    lines.join("\n"),
  );
}

/** A log entry of `aspire otel logs --format Json`: `source` is the logger's category. */
interface CliLog {
  resourceName?: string;
  source?: string;
  message?: string;
  exception?: string;
}

/**
 * The first line of the exception (its type and message), or the log message when there is none. Durations and quoted
 * names are masked, so that the same message about another subscription or command counts as one.
 */
function summaryOf(entry: CliLog): string {
  const text = entry.exception ?? entry.message ?? "";
  return (text.split("\n")[0] ?? "")
    .replaceAll(/\(\d+ms\)/g, "(… ms)")
    .replaceAll(/'[^']*'/g, "'…'")
    .slice(0, 160)
    .replaceAll("|", "\\|");
}

/** The logs of one severity, counted per service and message, as markdown. */
function logTable(
  severity: "error" | "warning",
  entries: readonly CliLog[],
  file: string,
): string[] {
  const counts = new Map<string, number>();
  for (const entry of entries) {
    const key = `| ${entry.resourceName ?? "?"} | ${summaryOf(entry)} |`;
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  return [
    severity === "error" ? "### Error logs" : "### Warning logs",
    "",
    entries.length === 0
      ? `No service logged ${severity === "error" ? "an error" : "a warning"} during the run.`
      : `${String(entries.length)} ${severity} logs (results/${file} has them all):`,
    "",
    ...(entries.length === 0
      ? []
      : [
          "| Service | Exception or message | count |",
          "|---|---|---|",
          ...[...counts.entries()]
            .toSorted((a, b) => b[1] - a[1])
            .map(([key, count]) => `${key} ${String(count)} |`),
        ]),
    "",
  ];
}

/**
 * Writes the run's error and warning logs (`aspire otel logs --search severity:...`) to results/error-logs.json and
 * results/warning-logs.json, and how many there were per service and message to results/error-logs.md: the first place
 * to look when a budget fails.
 */
export function exportErrorLogs(
  aspireCli: AspireCli,
  resultsDirectory: string,
  log: Log,
): void {
  const lines: string[] = [];
  for (const severity of ["error", "warning"] as const) {
    const output = aspireCli([
      "otel",
      "logs",
      "--search",
      `severity:${severity}`,
      "--format",
      "Json",
      "--limit",
      "2000",
    ]);
    const file = `${severity}-logs.json`;
    writeFileSync(path.join(resultsDirectory, file), output);
    const entries = JSON.parse(output) as CliLog[];
    lines.push(...logTable(severity, entries, file));
    log(`${severity} logs: ${String(entries.length)}`);
  }
  writeFileSync(path.join(resultsDirectory, "error-logs.md"), lines.join("\n"));
}
