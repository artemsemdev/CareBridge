import { describe, expect, it } from "vitest";
import {
  caseDetailSearchSchema,
  caseTabs,
  isCaseTab,
  toTabParam,
} from "@/features/care-management/case-detail/case-detail-search";

describe("caseDetailSearchSchema", () => {
  it.each(caseTabs)("keeps the tab %s", (tab) => {
    expect(caseDetailSearchSchema.parse({ tab })).toEqual({ tab });
  });

  it.each([{}, { tab: "billing" }, { tab: 3 }, { tab: ["care-plan"] }])(
    "falls back to no tab (the Overview) for %j",
    (search) => {
      expect(caseDetailSearchSchema.parse(search)).toEqual({ tab: undefined });
    },
  );

  it.each(["48h", "7d", "30d"])("keeps the observation range %s", (range) => {
    expect(
      caseDetailSearchSchema.parse({ tab: "observations", range }),
    ).toEqual({ tab: "observations", range });
  });

  it.each([{ range: "1y" }, { range: 7 }])(
    "falls back to no range (7 days) for %j",
    (search) => {
      expect(caseDetailSearchSchema.parse(search).range).toBeUndefined();
    },
  );

  it("keeps the timeline's known categories, in the filter's order", () => {
    expect(
      caseDetailSearchSchema.parse({
        tab: "timeline",
        category: "task,billing,alert",
      }),
    ).toEqual({ tab: "timeline", category: "alert,task" });
  });

  it.each([{ category: "billing" }, { category: 3 }, { category: "" }])(
    "falls back to no category (every one) for %j",
    (search) => {
      expect(caseDetailSearchSchema.parse(search).category).toBeUndefined();
    },
  );
});

describe("toTabParam", () => {
  it("leaves the default tab out of the address", () => {
    expect(toTabParam("overview")).toBeUndefined();
    expect(toTabParam("care-plan")).toBe("care-plan");
  });
});

describe("isCaseTab", () => {
  it("tells a tab from any other value", () => {
    expect(isCaseTab("audit")).toBe(true);
    expect(isCaseTab("Audit")).toBe(false);
  });
});
