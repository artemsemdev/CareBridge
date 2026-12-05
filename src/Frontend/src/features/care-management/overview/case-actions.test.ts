import { readFileSync } from "node:fs";
import { describe, expect, expectTypeOf, it } from "vitest";
import type { CaseAction } from "@/features/care-management/api/case-transitions";
import { caseStatuses } from "@/features/care-management/cases/case-list-search";
import { caseOutcomes } from "@/features/care-management/components/case-outcomes";
import {
  caseActionsByStatus,
  endingCancelsPlan,
} from "@/features/care-management/overview/case-actions";
import {
  buildCaseResponse,
  carePlanSummaryOf,
  buildCarePlan,
} from "@/features/care-management/testing/case-fixtures";
import type {
  CarePlanStatus,
  CaseOutcome,
  CaseStatus,
} from "@/shared/api/generated/care-management";
import { repoPath } from "@/test/repo-path";

/**
 * The case state machine as the context's README states it: the table under "Case" in
 * src/Contexts/CareManagement/README.md, one row per status (`| **OnHold** | 409 | 409 | Active | Closed | Readmitted |`)
 * and one column per action, where `409` is a change the status does not allow.
 */
function readmeCaseTransitions(): Map<string, Map<string, string>> {
  const readme = readFileSync(
    repoPath("src/Contexts/CareManagement/README.md"),
    "utf8",
  );
  const lines = readme.split("\n");
  const headerIndex = lines.findIndex((line) =>
    line.startsWith("| From \\ action |"),
  );
  const cells = (line: string) =>
    line
      .split("|")
      .slice(1, -1)
      .map((cell) => cell.trim().replaceAll("`", "").replaceAll("*", ""));
  const actions = cells(lines[headerIndex] ?? "").slice(1);
  const table = new Map<string, Map<string, string>>();
  for (const line of lines.slice(headerIndex + 2)) {
    if (!line.startsWith("|")) {
      break;
    }
    const [from = "", ...targets] = cells(line);
    // "Closed (terminal)" is the status Closed.
    const status = from.split(" ")[0] ?? "";
    table.set(
      status,
      new Map(actions.map((action, index) => [action, targets[index] ?? ""])),
    );
  }
  return table;
}

/** `PutOnHold` → `putOnHold`, `OnHold` → `onHold`: the README's C# names as the API's JSON values. */
function camelCase(name: string): string {
  return name.charAt(0).toLowerCase() + name.slice(1);
}

describe("caseActionsByStatus", () => {
  it("allows exactly the changes of the README's case state machine", () => {
    const readme = readmeCaseTransitions();
    expect([...readme.keys()].map(camelCase).toSorted()).toEqual(
      [...caseStatuses].toSorted(),
    );

    for (const [from, targets] of readme) {
      const allowed = [...targets]
        // Activate is intake's, not a change a user makes on the case page.
        .filter(([action, to]) => action !== "Activate" && to !== "409")
        .map(([action]) => camelCase(action));
      expect(
        [...caseActionsByStatus[camelCase(from) as CaseStatus]].toSorted(),
        `the actions allowed from ${from}`,
      ).toEqual(allowed.toSorted());
    }
  });

  it("offers each action of the API", () => {
    const offered = new Set(Object.values(caseActionsByStatus).flat());
    expect([...offered].toSorted()).toEqual([
      "close",
      "markReadmitted",
      "putOnHold",
      "resume",
    ] satisfies CaseAction[]);
  });
});

describe("caseOutcomes", () => {
  it("lists every outcome of the API, each once", () => {
    expectTypeOf<(typeof caseOutcomes)[number]>().toEqualTypeOf<
      NonNullable<CaseOutcome>
    >();
    expect(new Set(caseOutcomes).size).toBe(caseOutcomes.length);
  });
});

describe("endingCancelsPlan", () => {
  it.each<[CarePlanStatus, boolean]>([
    ["draft", true],
    ["active", true],
    ["completed", false],
    ["canceled", false],
  ])("for a %s plan is %s", (status, cancels) => {
    expect(
      endingCancelsPlan(carePlanSummaryOf(buildCarePlan({ status }))),
    ).toBe(cancels);
  });

  it("is false for a case without a plan", () => {
    expect(
      endingCancelsPlan(buildCaseResponse({ carePlan: null }).carePlan),
    ).toBe(false);
  });
});
