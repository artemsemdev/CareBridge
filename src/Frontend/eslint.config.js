// @ts-check
import js from "@eslint/js";
import pluginQuery from "@tanstack/eslint-plugin-query";
import pluginRouter from "@tanstack/eslint-plugin-router";
import reactHooks from "eslint-plugin-react-hooks";
import { reactRefresh } from "eslint-plugin-react-refresh";
import storybook from "eslint-plugin-storybook";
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

// eslint-plugin-storybook 10 types its configs against an older ESLint rule API than ESLint 10's defineConfig expects;
// the configs themselves work unchanged.
const storybookRecommended = /** @type {import("eslint").Linter.Config[]} */ (
  /** @type {unknown} */ (storybook.configs["flat/recommended"])
);

/**
 * No feature component over ~200 lines (#67): v0.6's case page was one 680-line component (F18). A screen is split into
 * a module per tab or section, each with small components. Blank lines and comments do not count; the limit is per
 * file, so it leaves 20 lines for the imports and props on top of a 200-line component. Tests, stories and test-only
 * code are not components and are left out.
 *
 * Exported for its own test (scripts/eslint/component-size-rule.test.ts).
 *
 * @type {import("eslint").Linter.Config}
 */
export const componentSizeConfig = {
  files: ["src/features/**/*.tsx"],
  ignores: [
    "src/features/**/*.test.tsx",
    "src/features/**/*.stories.tsx",
    "src/features/**/testing/**",
  ],
  rules: {
    "max-lines": [
      "error",
      { max: 220, skipBlankLines: true, skipComments: true },
    ],
  },
};

export default defineConfig([
  globalIgnores([
    "dist",
    "coverage",
    // Only generated code (pnpm api:generate), which pnpm api:check keeps in sync.
    "src/shared/api/generated",
    // The route tree, generated from src/routes by the TanStack Router plugin (#54).
    "src/routeTree.gen.ts",
    // The Storybook build and the visual tests' output (#52).
    "storybook-static",
    "playwright-report",
    "test-results",
  ]),
  {
    // Every file is type-checked: src through tsconfig.app.json, the tests through tsconfig.test.json, the stories
    // and .storybook through tsconfig.storybook.json, the config files, scripts and visual tests through
    // tsconfig.node.json.
    files: ["**/*.{js,ts,tsx}"],
    extends: [
      js.configs.recommended,
      tseslint.configs.strictTypeChecked,
      tseslint.configs.stylisticTypeChecked,
    ],
    languageOptions: {
      parserOptions: {
        projectService: {
          // public/theme-init.js is served as is (no build step) and belongs to no tsconfig project: it is checked
          // with the default compiler options.
          allowDefaultProject: ["public/*.js"],
        },
        tsconfigRootDir: import.meta.dirname,
      },
    },
  },
  {
    files: ["src/**/*.{ts,tsx}", ".storybook/**/*.{ts,tsx}"],
    extends: [
      // The Rules of Hooks plus the React Compiler rules (purity, refs, immutability, ...).
      reactHooks.configs.flat["recommended-latest"],
      reactRefresh.configs.vite(),
      // TanStack Query: complete query keys, stable query clients, no rest destructuring of query results, ...
      pluginQuery.configs["flat/recommended"],
      // TanStack Router: route options in the order its type inference needs (create-route-property-order).
      pluginRouter.configs["flat/recommended"],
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
    // The shadcn/ui components (#52) export their variant helpers and hooks next to the components, as shadcn/ui
    // generates them. Fast Refresh reloads such a file in full instead of hot-swapping it; nothing else changes.
    files: ["src/shared/ui/**/*.tsx"],
    rules: {
      "react-refresh/only-export-components": [
        "error",
        {
          allowConstantExport: true,
          allowExportNames: ["badgeVariants", "buttonVariants", "useSidebar"],
        },
      ],
    },
  },
  componentSizeConfig,
  {
    // The file routes (#54) export `Route`, the route's options, next to the components it renders. The router plugin
    // moves those components into a module of their own (code splitting), which is what Fast Refresh reloads.
    files: ["src/routes/**/*.tsx"],
    rules: {
      "react-refresh/only-export-components": "off",
    },
  },
  {
    // The stories (#52): Component Story Format rules, and play functions that await their interactions.
    files: ["src/**/*.stories.{ts,tsx}", ".storybook/**/*.{ts,tsx}"],
    extends: [storybookRecommended],
    rules: {
      // Stories and the Storybook preview are not hot-reloaded modules of the app.
      "react-refresh/only-export-components": "off",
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
    files: ["*.{js,ts}", "scripts/**/*.ts", "tests/**/*.ts"],
    languageOptions: {
      globals: globals.node,
    },
  },
  {
    files: ["public/*.js"],
    languageOptions: {
      globals: globals.browser,
    },
  },
]);
