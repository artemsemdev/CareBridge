import { fileURLToPath, URL } from "node:url";
import babel from "@rolldown/plugin-babel";
import tailwindcss from "@tailwindcss/vite";
import react, { reactCompilerPreset } from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// https://vite.dev/config/
export default defineConfig({
  plugins: [
    react(),
    // React Compiler through Babel, as @vitejs/plugin-react 6 documents for Vite 8: it memoizes components and hooks
    // at build time, so the code needs no manual useMemo/useCallback.
    babel({ presets: [reactCompilerPreset()] }),
    // Tailwind CSS 4, configured in CSS (src/app/index.css); there is no tailwind.config.js.
    tailwindcss(),
  ],
  resolve: {
    // Keep in sync with "paths" in tsconfig.app.json.
    alias: {
      "@": fileURLToPath(new URL("./src", import.meta.url)),
    },
  },
});
