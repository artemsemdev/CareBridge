/**
 * The E2E flake rate over a window of full runs (#90, test strategy §6: under 2 % over two weeks): the tests that
 * passed only on the retry, out of the tests that ran, summed over every `e2e-full.yml` run in the window.
 *
 *   node scripts/flake-rate.ts                    the last 14 days of e2e-full runs, through the GitHub CLI (gh)
 *   node scripts/flake-rate.ts --days 7 --branch master
 *   node scripts/flake-rate.ts results/results.json other/results.json   runs already on disk
 *
 * Each run's `e2e-full` artifact holds its Playwright JSON results (`results/results.json`); the artifact is kept for 14
 * days (e2e-full.yml), the length of the window. A run without results (cancelled, or failed before the tests ran) is
 * listed and left out of the rate. Prints Markdown, so the output can go into an issue or a release checklist.
 */
import { execFileSync } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { parseArgs } from "node:util";
import { flakeRate, flakeRateTarget, formatRate } from "./results.ts";
import type { JsonReport, JsonStats } from "./results.ts";

interface Run {
  label: string;
  stats: JsonStats | undefined;
}

interface GhRun {
  databaseId: number;
  createdAt: string;
  headBranch: string;
  conclusion: string;
  url: string;
}

const { values, positionals } = parseArgs({
  allowPositionals: true,
  options: {
    days: { type: "string", default: "14" },
    branch: { type: "string" },
    workflow: { type: "string", default: "e2e-full.yml" },
    artifact: { type: "string", default: "e2e-full" },
  },
});

function readStats(file: string): JsonStats | undefined {
  if (!existsSync(file)) {
    return undefined;
  }
  return (JSON.parse(readFileSync(file, "utf8")) as JsonReport).stats;
}

function gh(args: readonly string[]): string {
  return execFileSync("gh", args, {
    encoding: "utf8",
    stdio: ["ignore", "pipe", "pipe"],
  });
}

/** The workflow's completed runs created in the last `days` days, newest first, each with its results if any. */
function runsFromGitHub(days: number): Run[] {
  const since = Date.now() - days * 24 * 60 * 60 * 1000;
  const listed = JSON.parse(
    gh([
      "run",
      "list",
      "--workflow",
      values.workflow,
      "--status",
      "completed",
      "--limit",
      "200",
      "--json",
      "databaseId,createdAt,headBranch,conclusion,url",
      ...(values.branch === undefined ? [] : ["--branch", values.branch]),
    ]),
  ) as GhRun[];
  const directory = mkdtempSync(path.join(tmpdir(), "e2e-flake-rate-"));
  try {
    return listed
      .filter((run) => Date.parse(run.createdAt) >= since)
      .map((run) => {
        const target = path.join(directory, String(run.databaseId));
        try {
          gh([
            "run",
            "download",
            String(run.databaseId),
            "--name",
            values.artifact,
            "--dir",
            target,
          ]);
        } catch {
          // No artifact: expired, or the run never uploaded one.
        }
        return {
          label: `[${run.createdAt.slice(0, 10)} ${run.headBranch} (${run.conclusion})](${run.url})`,
          stats: readStats(path.join(target, "results", "results.json")),
        };
      });
  } finally {
    rmSync(directory, { recursive: true, force: true });
  }
}

const days = Number.parseInt(values.days, 10);
if (!Number.isInteger(days) || days <= 0) {
  throw new Error(`--days must be a positive integer, not "${values.days}".`);
}

const runs: Run[] =
  positionals.length > 0
    ? positionals.map((file) => ({ label: file, stats: readStats(file) }))
    : runsFromGitHub(days);

const measured = runs.flatMap((run) =>
  run.stats === undefined ? [] : [run.stats],
);
const total = flakeRate(measured);
const lines = [
  positionals.length > 0
    ? "### E2E flake rate"
    : `### E2E flake rate, ${values.workflow}, last ${String(days)} days`,
  "",
  "| Run | Ran | Flaky | Flake rate |",
  "| --- | ---: | ---: | ---: |",
  ...runs.map((run) => {
    if (run.stats === undefined) {
      return `| ${run.label} | no results | | |`;
    }
    const rate = flakeRate([run.stats]);
    // A run whose global setup failed has results but ran nothing.
    const percent =
      rate.ran === 0 ? "n/a" : `${(rate.rate * 100).toFixed(2)} %`;
    return `| ${run.label} | ${String(rate.ran)} | ${String(rate.flaky)} | ${percent} |`;
  }),
  "",
  measured.length === 0
    ? "No run with results in the window."
    : `**${formatRate(total)}** over ${String(measured.length)} run(s): ${
        total.rate < flakeRateTarget ? "within" : "above"
      } the target of under ${String(flakeRateTarget * 100)} %.`,
];
console.log(lines.join("\n"));
