// Prints a Markdown summary of the last `pnpm test:coverage` run (coverage/coverage-summary.json): the CI job summary
// of the `web` job and the coverage comment on pull requests. Run with `node scripts/coverage-summary.ts`.
//
// The thresholds themselves are enforced by Vitest (vitest.config.ts); this script only reports them. It also says
// when a gate matches no files, which Vitest passes over without a word.
import { readFileSync } from "node:fs";
import { matchesGlob, relative, resolve } from "node:path";
import { coverageThresholds } from "../coverage-thresholds.ts";

/** Marks the pull request comment, so CI updates its own comment instead of adding a new one on every push. */
const commentMarker = "<!-- carebridge-web-coverage -->";

const metrics = ["lines", "statements", "functions", "branches"] as const;
type Metric = (typeof metrics)[number];

interface Count {
  total: number;
  covered: number;
}

type FileSummary = Record<Metric, Count>;

const root = resolve(import.meta.dirname, "..");
const summaryPath = resolve(root, "coverage/coverage-summary.json");

let summary: Record<string, FileSummary>;
try {
  summary = JSON.parse(readFileSync(summaryPath, "utf8")) as Record<
    string,
    FileSummary
  >;
} catch (error) {
  console.error(
    `Cannot read ${relative(process.cwd(), summaryPath)}; run 'pnpm test:coverage' first.`,
  );
  throw error;
}

// The per-file entries, keyed by their path relative to src/Frontend ("total" is the aggregate, not a file).
const files = Object.entries(summary)
  .filter(([path]) => path !== "total")
  .map(([path, fileSummary]) => ({
    path: relative(root, path),
    summary: fileSummary,
  }));

function aggregate(entries: typeof files): Record<Metric, Count> {
  const totals = Object.fromEntries(
    metrics.map((metric) => [metric, { total: 0, covered: 0 }]),
  ) as Record<Metric, Count>;
  for (const entry of entries) {
    for (const metric of metrics) {
      totals[metric].total += entry.summary[metric].total;
      totals[metric].covered += entry.summary[metric].covered;
    }
  }
  return totals;
}

/** Percentage with two decimals, rounded down so 69.999 % never shows as 70 %; null when there is nothing to cover. */
function percent({ total, covered }: Count): number | null {
  return total === 0 ? null : Math.floor((covered / total) * 10000) / 100;
}

function cell(count: Count): string {
  const value = percent(count);
  return value === null
    ? "n/a"
    : `${String(value)} % (${String(count.covered)}/${String(count.total)})`;
}

function gate(count: Count, minimum: number): string {
  const value = percent(count);
  if (value === null) {
    return `≥ ${String(minimum)} %: no lines to cover`;
  }
  return `≥ ${String(minimum)} %: ${value >= minimum ? "pass" : "**FAIL**"}`;
}

function row(scope: string, entries: typeof files, minimum: number): string {
  const totals = aggregate(entries);
  return `| ${scope} | ${String(entries.length)} | ${metrics.map((metric) => cell(totals[metric])).join(" | ")} | ${gate(totals.lines, minimum)} |`;
}

const { global, features } = coverageThresholds;
const featureFiles = files.filter((file) =>
  matchesGlob(file.path, features.glob),
);
const featureScope = `\`${features.glob.replace(/\/\*\*$/, "")}\``;

const commit = process.env.COVERAGE_COMMIT_SHA;
const lines = [
  commentMarker,
  "### Web coverage (`src/Frontend`)",
  "",
  ...(commit ? [`Commit ${commit}.`, ""] : []),
  "| Scope | Files | Lines | Statements | Functions | Branches | Gate (lines) |",
  "| --- | ---: | ---: | ---: | ---: | ---: | --- |",
  row("`src` (all)", files, global.lines),
  featureFiles.length > 0
    ? row(featureScope, featureFiles, features.lines)
    : `| ${featureScope} | 0 | n/a | n/a | n/a | n/a | ≥ ${String(features.lines)} %: not active yet, no feature files; applies from the first one |`,
  "",
  "Line coverage is the gated metric ([ADR-019](https://github.com/artemsemdev/CareBridge/blob/master/docs/decisions/019-test-strategy-and-quality-gates.md)); Vitest enforces the gates.",
  "Branch numbers include the branches the React Compiler adds to components (its memoization cache), so they read lower than the source suggests.",
  "The HTML report is in the `web-coverage` artifact (`lcov-report/index.html`).",
];

console.log(lines.join("\n"));
