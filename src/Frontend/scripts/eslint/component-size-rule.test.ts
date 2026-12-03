// @vitest-environment node
// The component size limit of eslint.config.js (#67), run on generated files: syntax only, so no type information is
// needed.
import { Linter } from "eslint";
import tseslint from "typescript-eslint";
import { describe, expect, it } from "vitest";
import { componentSizeConfig } from "../../eslint.config.js";

const linter = new Linter({ configType: "flat" });

function lint(code: string, filename: string): string[] {
  return linter
    .verify(
      code,
      [
        {
          files: ["**/*.{ts,tsx}"],
          languageOptions: {
            parser: tseslint.parser,
            parserOptions: { ecmaFeatures: { jsx: true } },
          },
        },
        componentSizeConfig,
      ],
      filename,
    )
    .map((message) => message.ruleId ?? message.message);
}

/** A module of `lines` code lines, each followed by a blank line and a comment, which do not count. */
function moduleOf(lines: number): string {
  return Array.from(
    { length: lines },
    (_, index) =>
      `const value${String(index)} = ${String(index)};\n\n// A comment.`,
  ).join("\n");
}

const component = "src/features/care-management/care-plan/CarePlanView.tsx";

describe("the component size limit", () => {
  it("allows a feature component of up to 220 lines of code", () => {
    expect(lint(moduleOf(220), component)).toEqual([]);
  });

  it("rejects a longer feature component", () => {
    expect(lint(moduleOf(221), component)).toEqual(["max-lines"]);
  });

  it.each([
    "src/features/care-management/care-plan/CarePlanView.test.tsx",
    "src/features/care-management/care-plan/CarePlanView.stories.tsx",
    "src/features/care-management/testing/Fixtures.tsx",
    "src/features/care-management/api/care-plan.ts",
    "src/shared/ui/sidebar.tsx",
  ])("leaves out what is not a feature component: %s", (filename) => {
    expect(lint(moduleOf(400), filename)).toEqual([]);
  });
});
