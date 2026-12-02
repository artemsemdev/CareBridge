import { defineConfig, mergeConfig } from "vitest/config";
import { coverageThresholds } from "./coverage-thresholds.ts";
import viteConfig from "./vite.config.ts";

// Vitest reuses the app's Vite config (plugins, the "@" alias), so components are tested as the app compiles them,
// React Compiler included. See README.md, "Tests".
export default mergeConfig(
  viteConfig,
  defineConfig({
    test: {
      // jsdom rather than happy-dom: it is the DOM that React Testing Library, user-event and axe-core are tested
      // against, and it implements the APIs axe-core relies on. Layout, paint and real CSS are out of reach of both;
      // the Storybook and Playwright checks (#52, #56) cover those in a real browser.
      environment: "jsdom",
      include: ["src/**/*.test.{ts,tsx}"],
      setupFiles: ["./src/test/setup.ts"],
      // Every test starts with fresh mocks and stubs; a test never depends on what an earlier one left behind.
      restoreMocks: true,
      unstubEnvs: true,
      unstubGlobals: true,
      coverage: {
        provider: "v8",
        // Every source file counts, including those no test imports (they count as 0 %), so a new untested file
        // lowers the numbers instead of being left out of them.
        include: ["src/**/*.{ts,tsx}"],
        exclude: [
          "src/main.tsx",
          "src/test/**",
          "src/**/testing/**",
          "src/**/*.test.{ts,tsx}",
          "src/**/*.stories.{ts,tsx}",
          "src/**/*.d.ts",
          "src/**/types.ts",
          "src/**/*.types.ts",
        ],
        // text-summary for the terminal, lcov for the HTML report (coverage/lcov-report) and editor plugins,
        // json-summary for the CI summary and the pull request comment (scripts/coverage-summary.ts).
        reporter: ["text-summary", "lcov", "json-summary"],
        // Write the reports when a test fails too, so CI can still show the coverage of the run.
        reportOnFailure: true,
        thresholds: {
          lines: coverageThresholds.global.lines,
          // While src/features has no source files, this glob matches nothing and Vitest checks nothing for it
          // (it neither fails nor reports). scripts/coverage-summary.ts says so explicitly in the CI summary, and
          // the gate applies from the first feature file on, tested or not.
          [coverageThresholds.features.glob]: {
            lines: coverageThresholds.features.lines,
          },
        },
      },
    },
  }),
);
