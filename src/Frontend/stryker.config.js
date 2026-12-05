/**
 * StrykerJS (#95, test strategy layer 17): mutation testing of src/features with the Vitest runner (`pnpm
 * test:mutation`). The score is a reported trend, not a gate (ADR-019), so there is no break threshold.
 *
 * MUTATION_FEATURE limits the run to one feature folder (`MUTATION_FEATURE=monitoring pnpm test:mutation`); the
 * mutation workflow (.github/workflows/mutation.yml) runs one job per feature in parallel. The reports go to
 * ../../artifacts/mutation/Frontend.features[.<feature>]/reports (mutation-report.html and .json), next to the
 * Stryker.NET reports, where scripts/ci/mutation-summary.py reads them.
 */
const feature = process.env.MUTATION_FEATURE ?? "";
if (feature !== "" && !/^[a-z][a-z-]*$/.test(feature)) {
  throw new Error(
    `MUTATION_FEATURE must be a folder of src/features, not "${feature}".`,
  );
}
const scope = feature === "" ? "src/features" : `src/features/${feature}`;
const reports = `../../artifacts/mutation/Frontend.features${feature === "" ? "" : `.${feature}`}/reports`;

export default {
  // pnpm keeps the runner out of the core package's node_modules, where Stryker looks for "@stryker-mutator/*".
  plugins: ["@stryker-mutator/vitest-runner"],
  testRunner: "vitest",
  vitest: {
    // The "unit" project only, with longer timeouts (see the file).
    configFile: "vitest.mutation.config.ts",
    // Each mutant runs the tests that import its file, directly or not.
    related: true,
  },
  // The feature code that tests can check; test-only code, stories and the public index.ts are left out.
  mutate: [
    `${scope}/**/*.{ts,tsx}`,
    "!src/features/**/*.test.{ts,tsx}",
    "!src/features/**/*.stories.{ts,tsx}",
    "!src/features/**/testing/**",
    "!src/features/**/index.ts",
  ],
  // Stryker copies the app into .stryker-tmp; build and test output is not needed there.
  ignorePatterns: [
    "coverage",
    "dist",
    "storybook-static",
    "playwright-report",
    "test-results",
    "tests/visual",
  ],
  coverageAnalysis: "perTest",
  // Static mutants (module-level code) would rerun every test for each of them; they are left out.
  ignoreStatic: true,
  reporters: ["progress-append-only", "clear-text", "html", "json"],
  clearTextReporter: {
    reportMutants: false,
    reportTests: false,
    logTests: false,
  },
  htmlReporter: { fileName: `${reports}/mutation-report.html` },
  jsonReporter: { fileName: `${reports}/mutation-report.json` },
  thresholds: { high: 80, low: 60, break: null },
  // The initial run measures per-test coverage over every related test; the app-wide route tests make that slow.
  dryRunTimeoutMinutes: 30,
  timeoutMS: 10_000,
};
