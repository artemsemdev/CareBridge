import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import {
  formatTimelineCategories,
  parseTimelineCategories,
  timelineCategories,
} from "@/features/insights/timeline/timeline-categories";
import { repoPath } from "@/test/repo-path";

describe("timelineCategories", () => {
  it("are the API's TimelineCategory values", () => {
    const document = JSON.parse(
      readFileSync(repoPath("contracts/openapi/insights.v1.json"), "utf8"),
    ) as { components: { schemas: { TimelineCategory: { enum: string[] } } } };

    expect([...timelineCategories].sort()).toEqual(
      [...document.components.schemas.TimelineCategory.enum].sort(),
    );
  });
});

describe("parseTimelineCategories", () => {
  it("keeps the known categories, each once, in the filter's order", () => {
    expect(parseTimelineCategories("task,alert,billing,task")).toEqual([
      "alert",
      "task",
    ]);
  });

  it("reads no param, or only unknown ones, as every category", () => {
    expect(parseTimelineCategories(undefined)).toEqual([]);
    expect(parseTimelineCategories("billing")).toEqual([]);
  });
});

describe("formatTimelineCategories", () => {
  it("writes the categories in the filter's order", () => {
    expect(formatTimelineCategories(["task", "case"])).toBe("case,task");
  });

  it("leaves every category out of the address", () => {
    expect(formatTimelineCategories([])).toBeUndefined();
  });
});
