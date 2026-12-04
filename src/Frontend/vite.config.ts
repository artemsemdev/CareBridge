import { fileURLToPath, URL } from "node:url";
import babel from "@rolldown/plugin-babel";
import tailwindcss from "@tailwindcss/vite";
import { tanstackRouter } from "@tanstack/router-plugin/vite";
import react, { reactCompilerPreset } from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// https://vite.dev/config/
export default defineConfig({
  plugins: [
    // TanStack Router's file-based routing (#54). It must come before the React plugin. It writes the route tree of
    // src/routes to src/routeTree.gen.ts (committed, so `pnpm typecheck` works from a clean checkout) whenever Vite
    // starts: `pnpm dev`, `pnpm build`, `pnpm test` and Storybook. With autoCodeSplitting, each route's components
    // become their own chunk, loaded when the route is first visited; its guard and search schema stay in the main
    // bundle so that a navigation can be checked before the chunk loads.
    tanstackRouter({
      target: "react",
      routesDirectory: "./src/routes",
      generatedRouteTree: "./src/routeTree.gen.ts",
      autoCodeSplitting: true,
      // Tests and stories never sit in src/routes, but if one does, it must not become a route.
      routeFileIgnorePattern: String.raw`\.(test|stories)\.tsx?$`,
      // The style Prettier would write; the file is still excluded from Prettier and ESLint.
      quoteStyle: "double",
      semicolons: true,
    }),
    react(),
    // React Compiler through Babel, as @vitejs/plugin-react 6 documents for Vite 8: it memoizes components and hooks
    // at build time, so the code needs no manual useMemo/useCallback.
    babel({ presets: [reactCompilerPreset()] }),
    // Tailwind CSS 4, configured in CSS (src/app/index.css); there is no tailwind.config.js.
    tailwindcss(),
  ],
  build: {
    rolldownOptions: {
      output: {
        codeSplitting: {
          groups: [
            // React and React DOM in a chunk of their own: they change only with a React update, so browsers keep them
            // cached across deployments of the app (hashed names, `immutable`), and the app's own chunk stays under
            // Vite's 500 kB warning.
            {
              name: "react",
              test: /[\\/]node_modules[\\/](?:react|react-dom|scheduler)[\\/]/,
            },
            // The SignalR client of the live updates (#81), for the same reason: it changes only with its own update.
            {
              name: "signalr",
              test: /[\\/]node_modules[\\/]@microsoft[\\/]signalr[\\/]/,
            },
          ],
        },
      },
    },
  },
  resolve: {
    // Keep in sync with "paths" in tsconfig.app.json.
    alias: {
      "@": fileURLToPath(new URL("./src", import.meta.url)),
    },
  },
});
