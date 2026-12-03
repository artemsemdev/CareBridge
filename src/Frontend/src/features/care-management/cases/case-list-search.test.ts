import { describe, expect, it } from "vitest";
import {
  caseListSearchSchema,
  formatStatuses,
  hasFilters,
  parseStatuses,
  toCaseFilters,
} from "@/features/care-management/cases/case-list-search";

const parse = (search: Record<string, unknown>) =>
  caseListSearchSchema.parse(search);

describe("caseListSearchSchema", () => {
  it("reads every filter", () => {
    expect(
      parse({
        status: "active,onHold",
        dischargedFrom: "2026-11-01",
        dischargedTo: "2026-11-30",
        patientRef: "PT-0001",
      }),
    ).toEqual({
      status: "active,onHold",
      dischargedFrom: "2026-11-01",
      dischargedTo: "2026-11-30",
      patientRef: "PT-0001",
    });
  });

  it("has no filters by default", () => {
    expect(parse({})).toEqual({
      status: undefined,
      dischargedFrom: undefined,
      dischargedTo: undefined,
      patientRef: undefined,
    });
  });

  it("keeps the known statuses, once each, in the filter's order", () => {
    expect(parse({ status: "closed,archived,active,closed" }).status).toBe(
      "active,closed",
    );
  });

  it.each([
    ["only unknown statuses", "archived"],
    ["a status in another case", "OnHold"],
    ["an empty list", ""],
    ["a status that is not a string", 7],
    ["an array", ["active"]],
  ])("falls back to every status for %s", (_case, status) => {
    expect(parse({ status }).status).toBeUndefined();
  });

  it.each([
    ["not a date", "yesterday"],
    ["another format", "28/11/2026"],
    ["an impossible date", "2026-13-45"],
    ["a number", 20261128],
  ])("drops a discharge date that is %s", (_case, date) => {
    expect(parse({ dischargedFrom: date, dischargedTo: date })).toMatchObject({
      dischargedFrom: undefined,
      dischargedTo: undefined,
    });
  });

  it("upper-cases the patient reference search", () => {
    expect(parse({ patientRef: "pt-00012" }).patientRef).toBe("PT-00012");
  });

  it.each([
    ["no PT- prefix", "000123"],
    ["a name", "Jane"],
    ["too many digits", "PT-12345678901"],
    ["a number (the router parses ?patientRef=123 as JSON)", 123],
  ])("drops a patient reference search with %s", (_case, patientRef) => {
    expect(parse({ patientRef }).patientRef).toBeUndefined();
  });

  it("keeps the valid params when another one is invalid", () => {
    expect(parse({ status: "active", patientRef: "x" })).toMatchObject({
      status: "active",
      patientRef: undefined,
    });
  });

  it("drops params it does not know, the old page number included", () => {
    expect(parse({ page: 2, sort: "name" })).not.toHaveProperty("page");
  });
});

describe("statuses in the address", () => {
  it("parse and format round-trip in the filter's order", () => {
    expect(parseStatuses("readmitted,open")).toEqual(["open", "readmitted"]);
    expect(formatStatuses(["readmitted", "open"])).toBe("open,readmitted");
    expect(parseStatuses(undefined)).toEqual([]);
    expect(formatStatuses([])).toBeUndefined();
  });
});

describe("toCaseFilters", () => {
  it("turns the address into the API's filters, leaving out what is not set", () => {
    expect(
      toCaseFilters(parse({ status: "active,onHold", patientRef: "PT-9" })),
    ).toEqual({ status: ["active", "onHold"], patientRef: "PT-9" });
    expect(
      toCaseFilters(
        parse({ dischargedFrom: "2026-11-01", dischargedTo: "2026-11-02" }),
      ),
    ).toEqual({ dischargedFrom: "2026-11-01", dischargedTo: "2026-11-02" });
  });

  it("knows when a filter is set", () => {
    expect(hasFilters(parse({}))).toBe(false);
    expect(hasFilters(parse({ status: "nonsense" }))).toBe(false);
    expect(hasFilters(parse({ dischargedTo: "2026-11-02" }))).toBe(true);
  });
});
