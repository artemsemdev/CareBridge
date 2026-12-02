import { defineConfig, devices } from "@playwright/test";

/**
 * The visual regression tests (#52, test strategy layer 10): screenshots of the stories tagged "visual", in the light
 * and the dark theme, compared with the committed baselines in tests/visual/__screenshots__.
 *
 * Screenshots depend on the browser build, the fonts and the font rendering of the machine, so these tests run only
 * in the official Playwright container (mcr.microsoft.com/playwright, the version of @playwright/test), locally and in
 * CI alike: `pnpm test:visual` and `pnpm test:visual:update` start it (scripts/visual-tests.ts). Build Storybook first
 * (`pnpm build-storybook`). The end-to-end tests of #56 get their own configuration.
 */
export default defineConfig({
  testDir: "tests/visual",
  // One baseline per story and theme, without the platform suffix: the baselines always come from the container.
  snapshotPathTemplate: "{testDir}/__screenshots__/{arg}{ext}",
  outputDir: "test-results",
  fullyParallel: true,
  // Two browsers at a time, as many as CI's 4-CPU runners get by default. With Playwright's default locally (half the
  // CPUs: 8 on a 16-CPU Docker Desktop VM), the Storybook previews starved one another and a third of the renders,
  // axe included, did not finish within 15 s; with two, the whole run takes about 20 s.
  workers: 2,
  forbidOnly: process.env.CI !== undefined,
  retries: 0,
  reporter: [
    ["list"],
    ["html", { open: "never", outputFolder: "playwright-report" }],
  ],
  use: {
    baseURL: "http://127.0.0.1:6007",
    trace: "retain-on-failure",
  },
  expect: {
    toHaveScreenshot: {
      // No pixel may change. The container makes rendering deterministic, so a tolerance would only hide real
      // changes; the per-pixel color threshold (0.2, Playwright's default) absorbs anti-aliasing noise.
      maxDiffPixels: 0,
      animations: "disabled",
      caret: "hide",
      scale: "css",
    },
  },
  projects: [
    {
      name: "chromium",
      use: {
        ...devices["Desktop Chrome"],
        // Same viewport as the Storybook tests (vitest.config.ts): wide enough for the desktop sidebar.
        viewport: { width: 1280, height: 800 },
        deviceScaleFactor: 1,
      },
    },
  ],
  webServer: {
    command: "node scripts/serve-static.ts storybook-static 6007",
    url: "http://127.0.0.1:6007/index.json",
    reuseExistingServer: false,
    timeout: 30_000,
  },
});
