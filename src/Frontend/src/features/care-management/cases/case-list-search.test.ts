import { describe, expect, it } from "vitest";
import {
  caseListSearchSchema,
  maxCasePage,
} from "@/features/care-management/cases/case-list-search";

const parse = (search: Record<string, unknown>) =>
  caseListSearchSchema.parse(search);

describe("caseListSearchSchema", () => {
  it("reads the status and the page", () => {
    expect(parse({ status: "monitoring", page: 3 })).toEqual({
      status: "monitoring",
      page: 3,
    });
  });

  it("defaults to all statuses on page 1", () => {
    expect(parse({})).toEqual({ status: undefined, page: 1 });
  });

  it.each([
    ["an unknown status", { status: "archived" }],
    ["a status in another case", { status: "Monitoring" }],
    ["a status that is not a string", { status: 7 }],
  ])("falls back to all statuses for %s", (_case, search) => {
    expect(parse(search).status).toBeUndefined();
  });

  it.each([
    ["zero", 0],
    ["a negative page", -2],
    ["a fraction", 1.5],
    ["text", "two"],
    ["a number as text", "2"],
    ["a page past the last one", maxCasePage + 1],
    ["null", null],
  ])("falls back to page 1 for %s", (_case, page) => {
    expect(parse({ page }).page).toBe(1);
  });

  it("keeps the valid params when another one is invalid", () => {
    expect(parse({ status: "closed", page: "x" })).toEqual({
      status: "closed",
      page: 1,
    });
  });

  it("drops params it does not know", () => {
    expect(parse({ page: 2, sort: "name" })).toEqual({
      status: undefined,
      page: 2,
    });
  });
});
