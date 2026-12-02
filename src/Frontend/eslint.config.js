// @ts-check
import js from "@eslint/js";
import pluginQuery from "@tanstack/eslint-plugin-query";
import reactHooks from "eslint-plugin-react-hooks";
import { reactRefresh } from "eslint-plugin-react-refresh";
import { defineConfig, globalIgnores } from "eslint/config";
import globals from "globals";
import tseslint from "typescript-eslint";

const handWrittenDtoMessage =
  "API shapes are generated, not written by hand (#53): import the type from @/shared/api/generated/<context> " +
  "(every schema is exported under its own name). For a view model, choose a name without Dto/Request/Response.";

/**
 * "No hand-written DTO types" (#53). The request and response types of the API come only from the OpenAPI documents
 * (`pnpm api:generate`), so a breaking API change fails `pnpm typecheck` instead of drifting silently, as v0.6's
 * hand-copied types did (F18). Two cheap, syntax-only checks enforce it in all of src (the generated folder is
 * ignored):
 *
 * - no interface, type alias or class named `*Dto`, `*DTO`, `*Request` or `*Response`: those names are what a
 *   hand-copied API type is called. A generated type is imported under its schema name instead;
 * - no import of `openapi-fetch` outside src/shared/api (features use the generated per-context clients), no relative
 *   import of a generated file (always `@/shared/api/generated/...`), no import of an OpenAPI fixture, and nothing
 *   from the legacy v0.6 SPA.
 *
 * Exported for its own test (scripts/eslint/api-contract-rules.test.ts).
 *
 * @type {import("eslint").Linter.RulesRecord}
 */
export const apiContractRules = {
  "no-restricted-syntax": [
    "error",
    ...[
      "TSInterfaceDeclaration",
      "TSTypeAliasDeclaration",
      "ClassDeclaration",
    ].map((node) => ({
      selector: `${node}[id.name=/(Dto|DTO|Request|Response)$/]`,
      message: handWrittenDtoMessage,
    })),
  ],
  "no-restricted-imports": [
    "error",
    {
      paths: [
        {
          name: "openapi-fetch",
          message:
            "Use the generated client of the context (@/shared/api/generated/<context>) with unwrap() from @/shared/api.",
        },
      ],
      patterns: [
        {
          group: [
            "./generated/*",
            "../**/generated/*",
            "**/shared/api/generated/*",
            "!@/shared/api/generated/*",
          ],
          message:
            "Import generated API code as @/shared/api/generated/<context>.",
        },
        {
          group: ["**/__fixtures__/**"],
          message:
            "OpenAPI fixtures feed the code generator only; import the generated types.",
        },
        {
          group: ["**/web/carebridge-ui/**"],
          message:
            "The legacy v0.6 SPA's hand-copied types are not used in v2; import the generated types.",
        },
      ],
    },
  ],
};

export default defineConfig([
  // src/shared/api/generated holds only generated code (pnpm api:generate), which pnpm api:check keeps in sync.
  globalIgnores(["dist", "coverage", "src/shared/api/generated"]),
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
      // TanStack Query: complete query keys, stable query clients, no rest destructuring of query results, ...
      pluginQuery.configs["flat/recommended"],
    ],
    languageOptions: {
      globals: globals.browser,
    },
    rules: apiContractRules,
  },
  {
    // The API layer itself wraps openapi-fetch; the naming rule still applies to it.
    files: ["src/shared/api/**/*.{ts,tsx}"],
    rules: {
      "no-restricted-imports": "off",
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
