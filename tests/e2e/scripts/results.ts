/**
 * Playwright's JSON results (results/results.json, written on CI) as the scripts read them, and the flake rate of a
 * run: the job summary (summary.ts) reports it per run, flake-rate.ts over a window of runs (test strategy §6).
 */

export interface JsonTest {
  projectName: string;
  status: "expected" | "unexpected" | "flaky" | "skipped";
}

export interface JsonSpec {
  title: string;
  file: string;
  line: number;
  tests: JsonTest[];
}

export interface JsonSuite {
  title: string;
  specs?: JsonSpec[];
  suites?: JsonSuite[];
}

export interface JsonStats {
  duration: number;
  expected: number;
  unexpected: number;
  flaky: number;
  skipped: number;
}

export interface JsonReport {
  suites: JsonSuite[];
  errors: { message?: string }[];
  stats: JsonStats;
}

/**
 * The flake rate of one run or of several: the tests that passed only on the retry (`flaky`) out of the tests that ran
 * (passed, failed or flaky; skipped tests did not run). The setup project's tests count like any other.
 */
export interface FlakeRate {
  flaky: number;
  ran: number;
  /** `flaky / ran`, between 0 and 1; 0 when nothing ran. */
  rate: number;
}

export function flakeRate(stats: readonly JsonStats[]): FlakeRate {
  const flaky = stats.reduce((sum, run) => sum + run.flaky, 0);
  const ran = stats.reduce(
    (sum, run) => sum + run.expected + run.unexpected + run.flaky,
    0,
  );
  return { flaky, ran, rate: ran === 0 ? 0 : flaky / ran };
}

/** The acceptance criterion of #90: under 2 % over two weeks of full runs. */
export const flakeRateTarget = 0.02;

export function formatRate(rate: FlakeRate): string {
  return `${(rate.rate * 100).toFixed(2)} % (${String(rate.flaky)} flaky of ${String(rate.ran)} run)`;
}
