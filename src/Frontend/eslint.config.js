// @ts-check
import js from "@eslint/js";
import reactHooks from "eslint-plugin-react-hooks";
import { reactRefresh } from "eslint-plugin-react-refresh";
import { defineConfig, globalIgnores } from "eslint/config";
import globals from "globals";
import tseslint from "typescript-eslint";

export default defineConfig([
  globalIgnores(["dist", "coverage"]),
  {
    // Every file is type-checked: src through tsconfig.app.json, the tests through tsconfig.test.json, the config
    // files and scripts through tsconfig.node.json.
    files: ["**/*.{js,ts,tsx}"],
    extends: [
      js.configs.recommended,
      tseslint.configs.strictTypeChecked,
      tseslint.configs.stylisticTypeChecked,
    ],
    languageOptions: {
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
  },
  {
    files: ["src/**/*.{ts,tsx}"],
    extends: [
      // The Rules of Hooks plus the React Compiler rules (purity, refs, immutability, ...).
      reactHooks.configs.flat["recommended-latest"],
      reactRefresh.configs.vite(),
    ],
    languageOptions: {
      globals: globals.browser,
    },
  },
  {
    // The tests and the test utilities. They import Vitest's functions explicitly (no globals), so the type-aware
    // rules see their real types.
    files: [
      "src/**/*.test.{ts,tsx}",
      "src/test/**/*.{ts,tsx}",
      "src/**/testing/**/*.{ts,tsx}",
    ],
    rules: {
      // Fast Refresh does not apply to tests, which may define small components next to the tests.
      "react-refresh/only-export-components": "off",
    },
  },
  {
    files: ["*.{js,ts}", "scripts/**/*.ts"],
    languageOptions: {
      globals: globals.node,
    },
  },
]);
