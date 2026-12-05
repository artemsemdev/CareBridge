import { defineConfig, mergeConfig } from "vitest/config";
import viteConfig from "./vite.config.ts";
import { unitProject } from "./vitest.config.ts";

// The Vitest configuration of the mutation tests (#95, `pnpm test:mutation`, stryker.config.js): the app's Vite config
// and the "unit" project of vitest.config.ts, nothing else. StrykerJS's Vitest runner has no option to pick a project,
// and the Storybook projects would start Chromium for every mutant. Coverage is off: Stryker measures its own.
//
// The tests run on instrumented sources, several processes at once, so they get more time: a 6 s wait for queries
// (src/test/mutation-setup.ts) and a 10 s test timeout instead of 3 s and 5 s.
export default mergeConfig(
  viteConfig,
  defineConfig({
    test: {
      projects: [
        {
          ...unitProject,
          test: {
            ...unitProject.test,
            setupFiles: ["./src/test/setup.ts", "./src/test/mutation-setup.ts"],
            testTimeout: 10_000,
          },
        },
      ],
    },
  }),
);
