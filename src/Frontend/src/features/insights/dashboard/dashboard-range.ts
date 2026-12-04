import * as z from "zod/mini";

/**
 * The date ranges of the dashboard's charts (`/insights?range=7d`): the last 7, 30 or 90 UTC days, today included.
 * 30 days, the API's own default and the window of the readmission risk proxy, stays out of the address.
 */
export const dashboardRanges = ["7d", "30d", "90d"] as const;

export type DashboardRange = (typeof dashboardRanges)[number];

export const defaultDashboardRange: DashboardRange = "30d";

/** The number of UTC days in each range. */
export const dashboardRangeDays: Record<DashboardRange, number> = {
  "7d": 7,
  "30d": 30,
  "90d": 90,
};

/** How the range selector and the chart summaries name each range ("the last 30 days"). */
export const dashboardRangeLabels: Record<DashboardRange, string> = {
  "7d": "7 days",
  "30d": "30 days",
  "90d": "90 days",
};

const day = 24 * 60 * 60 * 1000;

/** A time's UTC calendar date, as the API takes it: `2026-12-04`. */
export function toUtcDate(time: number): string {
  return new Date(time).toISOString().slice(0, 10);
}

/**
 * The API's `from` and `to` for a range at the time `now`: UTC dates, both included, `to` today. The API defaults to
 * the same 30 days; the dates are sent anyway, so a range always means the days the screen names.
 */
export function dashboardRangeDates(
  range: DashboardRange,
  now: number,
): { from: string; to: string } {
  return {
    from: toUtcDate(now - (dashboardRangeDays[range] - 1) * day),
    to: toUtcDate(now),
  };
}

/** The `range` param for a range: none for the default. */
export function toDashboardRangeParam(
  range: DashboardRange,
): DashboardSearch["range"] {
  // `30d`, the default (`defaultDashboardRange`), is left out.
  return range === "30d" ? undefined : range;
}

/**
 * The search params of `/insights`, the dashboard (#87): the charts' range, so a link, a bookmark or a reload shows the
 * same days. An unknown value (`?range=1y`) falls back to the default and the router writes the corrected address back.
 */
export const dashboardSearchSchema = z.object({
  // `30d`, the default, stays out of the address: `?range=30d` falls back to it.
  range: z.catch(z.optional(z.enum(["7d", "90d"])), undefined),
});

/** The validated search params of `/insights`, as `useSearch` returns them. */
export type DashboardSearch = z.output<typeof dashboardSearchSchema>;

/** The range the address shows. */
export function dashboardRangeOf(search: DashboardSearch): DashboardRange {
  return search.range ?? defaultDashboardRange;
}
