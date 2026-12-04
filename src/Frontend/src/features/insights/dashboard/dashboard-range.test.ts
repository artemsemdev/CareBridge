import { describe, expect, it } from "vitest";
import {
  dashboardRangeDates,
  dashboardRangeOf,
  dashboardSearchSchema,
  toDashboardRangeParam,
} from "@/features/insights/dashboard/dashboard-range";
import { formatAsOf } from "@/features/insights/dashboard/section";

describe("the dashboard's search params", () => {
  it.each([
    [{ range: "7d" }, { range: "7d" }],
    [{ range: "90d" }, { range: "90d" }],
    // The default stays out of the address.
    [{ range: "30d" }, {}],
    // Anything else falls back to it.
    [{ range: "1y" }, {}],
    [{ range: 7 }, {}],
    [{}, {}],
  ])("reads %j as %j", (input, expected) => {
    expect(dashboardSearchSchema.parse(input)).toEqual(expected);
  });

  it("maps the address to a range and back", () => {
    expect(dashboardRangeOf({})).toBe("30d");
    expect(dashboardRangeOf({ range: "90d" })).toBe("90d");
    expect(toDashboardRangeParam("30d")).toBeUndefined();
    expect(toDashboardRangeParam("7d")).toBe("7d");
  });
});

describe("dashboardRangeDates", () => {
  const now = Date.parse("2026-12-04T23:59:00Z");

  it.each([
    ["7d", "2026-11-28"],
    ["30d", "2026-11-05"],
    ["90d", "2026-09-06"],
  ] as const)("asks for %s as UTC days ending today", (range, from) => {
    expect(dashboardRangeDates(range, now)).toEqual({ from, to: "2026-12-04" });
  });

  it("counts days in UTC, whatever the local time", () => {
    expect(
      dashboardRangeDates("7d", Date.parse("2026-12-05T00:30:00+02:00")),
    ).toEqual({ from: "2026-11-28", to: "2026-12-04" });
  });
});

describe("formatAsOf", () => {
  it("shows the time of the figures in UTC, with seconds", () => {
    expect(formatAsOf("2026-12-04T09:30:05.123456+00:00")).toBe("09:30:05 UTC");
    expect(formatAsOf("not a time")).toBe("not a time");
  });
});
