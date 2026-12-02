// @vitest-environment node
// The "no hand-written DTO types" rules of eslint.config.js (#53), run on snippets: syntax only, so no type
// information is needed.
import { Linter } from "eslint";
import tseslint from "typescript-eslint";
import { describe, expect, it } from "vitest";
import { apiContractRules } from "../../eslint.config.js";

const linter = new Linter({ configType: "flat" });

function lint(code: string): string[] {
  return linter
    .verify(
      code,
      [
        {
          files: ["**/*.ts"],
          languageOptions: { parser: tseslint.parser },
          rules: apiContractRules,
        },
      ],
      "src/features/care-management/api/cases.ts",
    )
    .map((message) => message.ruleId ?? message.message);
}

describe("the API contract rules", () => {
  it.each([
    "interface CaseDto { id: string }",
    "export interface CaseSummaryDTO { id: string }",
    "type OpenCaseRequest = { title: string };",
    "export type GetCaseResponse = { id: string };",
    "class CaseDto { id = '' }",
  ])("reject a hand-written API type: %s", (code) => {
    expect(lint(code)).toEqual(["no-restricted-syntax"]);
  });

  it.each([
    'import type { GetCaseResponse } from "@/shared/api/generated/care-management";',
    'import { careManagementApi } from "@/shared/api/generated/care-management";',
    'import { handlers } from "@/shared/api/generated/testing";',
    "interface CaseFilters { status?: string }",
    "type CaseRow = { id: string };",
    "interface ResponsiveLayout { columns: number }",
  ])("allow generated types and other names: %s", (code) => {
    expect(lint(code)).toEqual([]);
  });

  it.each([
    'import createClient from "openapi-fetch";',
    'import type { paths } from "../../../shared/api/generated/care-management";',
    'import type { paths } from "./generated/care-management";',
    'import document from "@/shared/api/__fixtures__/sample-context.v1.json";',
    'import type { Case } from "../../../../web/carebridge-ui/src/types";',
  ])("reject API shapes from anywhere else: %s", (code) => {
    expect(lint(code)).toEqual(["no-restricted-imports"]);
  });
});
