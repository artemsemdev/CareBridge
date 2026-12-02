// @ts-check
import js from "@eslint/js";
import playwright from "eslint-plugin-playwright";
import { defineConfig, globalIgnores } from "eslint/config";
import globals from "globals";
import tseslint from "typescript-eslint";

// The same type-checked rule sets as src/Frontend (eslint.config.js), plus eslint-plugin-playwright, which bans the
// sleeps and the other waits that make end-to-end tests flaky (test strategy §5.4).
export default defineConfig([
  globalIgnores(["playwright-report", "test-results", "results", ".auth"]),
  {
    files: ["**/*.{js,ts}"],
    extends: [
      js.configs.recommended,
      tseslint.configs.strictTypeChecked,
      tseslint.configs.stylisticTypeChecked,
    ],
    languageOptions: {
      globals: globals.node,
      parserOptions: {
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
  },
  {
    files: ["tests/**/*.ts", "support/**/*.ts"],
    extends: [playwright.configs["flat/recommended"]],
    rules: {
      // No sleeps (ADR-019 §5): wait with web-first assertions (`await expect(locator).toBeVisible()`) instead.
      "playwright/no-wait-for-timeout": "error",
      "playwright/no-networkidle": "error",
      "playwright/no-force-option": "error",
      // A skipped test hides a gap. Skips that depend on the environment (legacy stack not running) say why, with
      // test.skip(condition, reason), which this rule allows.
      "playwright/no-skipped-test": ["error", { allowConditional: true }],
      // Page objects (support/pages) hold the assertions; the tests call them.
      "playwright/expect-expect": [
        "error",
        { assertFunctionPatterns: ["^expect", "^check", "^signIn"] },
      ],
    },
  },
]);
