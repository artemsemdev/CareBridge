/**
 * Writes the Markdown summary of an E2E run for the GitHub job summary, from Playwright's JSON results
 * (results/results.json, written on CI): the counts, the flaky tests (failed, then passed on the retry) and the failed
 * ones, with where to find their traces. Usage: `node scripts/summary.ts "<title>" >> "$GITHUB_STEP_SUMMARY"`.
 */
import { existsSync, readFileSync } from "node:fs";
import path from "node:path";

interface JsonTest {
  projectName: string;
  status: "expected" | "unexpected" | "flaky" | "skipped";
}

interface JsonSpec {
  title: string;
  file: string;
  line: number;
  tests: JsonTest[];
}

interface JsonSuite {
  title: string;
  specs?: JsonSpec[];
  suites?: JsonSuite[];
}

interface JsonReport {
  suites: JsonSuite[];
  errors: { message?: string }[];
  stats: {
    duration: number;
    expected: number;
    unexpected: number;
    flaky: number;
    skipped: number;
  };
}

const title = process.argv[2] ?? "End-to-end tests";
const resultsFile = path.join(
  import.meta.dirname,
  "..",
  "results",
  "results.json",
);

function* specsOf(
  suite: JsonSuite,
  parents: readonly string[],
): Generator<{ name: string; spec: JsonSpec }> {
  const names = suite.title === "" ? parents : [...parents, suite.title];
  for (const spec of suite.specs ?? []) {
    yield { name: [...names.slice(1), spec.title].join(" › "), spec };
  }
  for (const child of suite.suites ?? []) {
    yield* specsOf(child, names);
  }
}

const lines = [`### ${title}`, ""];

if (!existsSync(resultsFile)) {
  lines.push(
    "No results: the run did not get as far as the tests (see the job log and the `e2e-*` artifact's `results/` folder for the AppHost log).",
  );
} else {
  const report = JSON.parse(readFileSync(resultsFile, "utf8")) as JsonReport;
  const { stats } = report;
  const failed = stats.unexpected;
  const verdict =
    failed > 0 || report.errors.length > 0
      ? "Failed"
      : stats.flaky > 0
        ? "Passed with flaky tests"
        : "Passed";
  lines.push(
    `**${verdict}** in ${(stats.duration / 1000).toFixed(0)} s (global setup and teardown included).`,
    "",
    "| Passed | Failed | Flaky | Skipped |",
    "| ---: | ---: | ---: | ---: |",
    `| ${String(stats.expected)} | ${String(failed)} | ${String(stats.flaky)} | ${String(stats.skipped)} |`,
    "",
  );

  const byStatus = (status: JsonTest["status"]) =>
    report.suites
      .flatMap((suite) => [...specsOf(suite, [])])
      .flatMap(({ name, spec }) =>
        spec.tests
          .filter((test) => test.status === status)
          .map(
            (test) =>
              `- \`[${test.projectName}]\` ${name} (\`${spec.file}:${String(spec.line)}\`)`,
          ),
      );

  const unexpected = byStatus("unexpected");
  if (unexpected.length > 0) {
    lines.push("**Failed**", "", ...unexpected, "");
  }
  const flaky = byStatus("flaky");
  if (flaky.length > 0) {
    lines.push(
      "**Flaky** (failed, then passed on the retry; test strategy §6: open a `flaky-test` issue)",
      "",
      ...flaky,
      "",
    );
  }
  for (const error of report.errors) {
    lines.push(
      "**Error outside the tests**",
      "",
      "```",
      (error.message ?? "").split("\n").slice(0, 20).join("\n"),
      "```",
      "",
    );
  }
  if (unexpected.length > 0 || flaky.length > 0) {
    lines.push(
      "Traces, videos and screenshots of each failed attempt are in the `test-results` folder of the run's artifact; " +
        "open a trace with `pnpm exec playwright show-trace <trace.zip>` or at https://trace.playwright.dev. The " +
        "HTML report is in its `playwright-report` folder (`pnpm exec playwright show-report <folder>`).",
      "",
    );
  }
}

console.log(lines.join("\n"));
