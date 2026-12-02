import type { Decorator, Preview } from "@storybook/react-vite";
import { ThemeProvider } from "@/shared/theme/ThemeProvider";
import "@/app/index.css";

/**
 * Renders every story inside the app's ThemeProvider, in the theme chosen in the toolbar (or set by the test project:
 * vitest.config.ts runs every story once per theme). The preference is not stored, so a story never inherits the
 * theme of an earlier one.
 */
const withTheme: Decorator = (Story, context) => {
  const theme = context.globals.theme === "dark" ? "dark" : "light";
  return (
    <ThemeProvider key={theme} storage={null} defaultPreference={theme}>
      <Story />
    </ThemeProvider>
  );
};

const preview: Preview = {
  decorators: [withTheme],
  globalTypes: {
    theme: {
      description: "Color theme",
      toolbar: {
        title: "Theme",
        icon: "mirror",
        items: [
          { value: "light", title: "Light", icon: "sun" },
          { value: "dark", title: "Dark", icon: "moon" },
        ],
        dynamicTitle: true,
      },
    },
  },
  initialGlobals: {
    theme: "light",
  },
  parameters: {
    a11y: {
      // Any axe violation fails the story's test (pnpm test:storybook), not only a warning in the panel.
      test: "error",
    },
    controls: {
      matchers: {
        color: /(background|color)$/i,
        date: /Date$/i,
      },
    },
  },
};

export default preview;
