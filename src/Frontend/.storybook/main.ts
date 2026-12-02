import type { StorybookConfig } from "@storybook/react-vite";

// Storybook for the design system and the app shell (#52). It builds with the app's Vite config (vite.config.ts: the
// React Compiler, Tailwind CSS, the "@" alias), so a story renders a component exactly as the app compiles it.
// See README.md, "Storybook".
const config: StorybookConfig = {
  stories: ["../src/**/*.stories.tsx"],
  addons: [
    // axe on every story: the Accessibility panel in the UI, and a failing test for any violation (preview.tsx).
    "@storybook/addon-a11y",
    // Runs the stories as Vitest tests in Chromium (vitest.config.ts, the storybook projects).
    "@storybook/addon-vitest",
  ],
  framework: {
    name: "@storybook/react-vite",
    options: {},
  },
  core: {
    disableTelemetry: true,
  },
  viteFinal: (viteConfig) => ({
    ...viteConfig,
    build: {
      ...viteConfig.build,
      // The static Storybook is a review and test artifact, not a page users download: its large chunks (React, Radix
      // and Storybook's own preview runtime) are expected, so Vite's 500 kB warning would only be noise.
      chunkSizeWarningLimit: 2000,
    },
  }),
};

export default config;
