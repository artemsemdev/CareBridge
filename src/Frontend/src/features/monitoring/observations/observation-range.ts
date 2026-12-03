/**
 * The time ranges the Observations tab shows (`/cases/{id}?tab=observations&range=48h`): the last 48 hours, 7 days or
 * 30 days up to now. 48 hours and 7 days are the windows of the weight-gain trend rule; 30 days covers the usual
 * post-discharge follow-up. 7 days, the default, stays out of the address.
 */
export const observationRanges = ["48h", "7d", "30d"] as const;

export type ObservationRange = (typeof observationRanges)[number];

export const defaultObservationRange: ObservationRange = "7d";

/** The length of each range in hours. */
export const observationRangeHours: Record<ObservationRange, number> = {
  "48h": 48,
  "7d": 7 * 24,
  "30d": 30 * 24,
};

/** How the range selector and the chart summaries name each range ("the last 7 days"). */
export const observationRangeLabels: Record<ObservationRange, string> = {
  "48h": "48 hours",
  "7d": "7 days",
  "30d": "30 days",
};

/** The `range` param for a range: none for the default. */
export function toRangeParam(
  range: ObservationRange,
): ObservationRange | undefined {
  return range === defaultObservationRange ? undefined : range;
}
