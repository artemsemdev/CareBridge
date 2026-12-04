import { defineConfig, devices } from "@playwright/test";
import type { ReporterDescription } from "@playwright/test";
import { environment } from "./support/environment.ts";

/**
 * The end-to-end tests (#56, test strategy layer 12) in Chromium against the whole system: the BFF, Keycloak, the SPA
 * and, with E2E_LEGACY, the legacy stack. The global setup starts the AppHost unless E2E_BASE_URL points at a running
 * environment (README.md). `pnpm test:smoke` runs the tests tagged @smoke, the pull request gate; `pnpm test` runs all
 * of them, as the full-suite workflow does.
 */

const ciReporters: ReporterDescription[] = [
  // The JUnit file for tools that read it; the JSON results for the job summary (scripts/summary.ts), which lists
  // flaky tests (failed, then passed on the retry), something JUnit cannot express.
  ["junit", { outputFile: "results/junit.xml" }],
  ["json", { outputFile: "results/results.json" }],
];

export default defineConfig({
  testDir: "tests",
  outputDir: "test-results",
  globalSetup: "./global-setup.ts",
  fullyParallel: true,
  forbidOnly: environment.isCi,
  // One retry on CI, to capture a trace of a failure and to tell a flaky test from a broken one. A test that passes on
  // the retry is reported as flaky, never as passed (test strategy §6). No retries locally.
  retries: environment.isCi ? 1 : 0,
  // Sign-ins hit Keycloak and the Vite dev server compiles each route on its first visit; four browsers at a time is
  // what a 4-CPU CI runner handles next to the AppHost.
  workers: 4,
  timeout: 60_000,
  expect: { timeout: 15_000 },
  reporter: [
    ["list"],
    ["html", { open: "never", outputFolder: "playwright-report" }],
    ...(environment.isCi ? ciReporters : []),
  ],
  use: {
    baseURL: environment.baseUrl,
    // Failure artifacts: the trace (network, DOM snapshots, console), a video and a screenshot of every failed test.
    trace: "retain-on-failure",
    video: "retain-on-failure",
    screenshot: "only-on-failure",
    // The browser trusts the ASP.NET Core development certificate (`dotnet dev-certs https --trust`); see README.md.
    ignoreHTTPSErrors: environment.ignoreHttpsErrors,
    navigationTimeout: 30_000,
    locale: "en-US",
    timezoneId: "UTC",
    // Live updates (#81) toast an alert in every coordinator's browser, so a test sees toasts that other workers'
    // alerts raise, at any moment. With reduced motion a toast is never partly transparent (Sonner drops its fade),
    // which keeps an axe check that meets one from failing the colour-contrast rule on a toast caught mid-fade.
    reducedMotion: "reduce",
  },
  projects: [
    {
      name: "setup",
      testMatch: /.*\.setup\.ts/,
      use: {
        ...devices["Desktop Chrome"],
        viewport: { width: 1280, height: 800 },
      },
    },
    {
      name: "chromium",
      dependencies: ["setup"],
      testIgnore: /.*\.setup\.ts/,
      // Wide enough for the desktop sidebar, as in the SPA's Storybook and visual tests.
      use: {
        ...devices["Desktop Chrome"],
        viewport: { width: 1280, height: 800 },
      },
    },
  ],
});
