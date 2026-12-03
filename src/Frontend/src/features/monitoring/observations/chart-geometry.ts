import { toNumber } from "@/features/monitoring/components/grading";
import type {
  RangeResponse,
  Severity,
  ThresholdBandResponse,
  ThresholdRuleResponse,
} from "@/shared/api/generated/monitoring";

/**
 * The geometry of a vitals chart, kept apart from the drawing so it can be tested on its own: the plot area, the value
 * and time scales, the axis ticks and the band regions. Pure functions of the readings, the type and the window.
 */

/**
 * The chart's coordinate system (the SVG `viewBox`); the SVG scales to the width of its container. The right margin
 * holds the band labels ("High > 160"), next to their limit lines and clear of the readings.
 */
export const chartBox = {
  width: 640,
  height: 220,
  top: 12,
  right: 88,
  bottom: 28,
  left: 44,
} as const;

export const plotArea = {
  left: chartBox.left,
  right: chartBox.width - chartBox.right,
  top: chartBox.top,
  bottom: chartBox.height - chartBox.bottom,
} as const;

/** A linear map from `domain` to `[start, end]`. */
export function linearScale(
  [domainStart, domainEnd]: readonly [number, number],
  start: number,
  end: number,
): (value: number) => number {
  const span = domainEnd - domainStart;
  return (value) =>
    span === 0
      ? (start + end) / 2
      : start + ((value - domainStart) / span) * (end - start);
}

/**
 * The values the vertical axis spans: the readings and the limits of the type's bands, with a margin, so a normal
 * series still shows where its bands start. Kept inside the plausible range, the values the API accepts at all.
 */
export function valueDomain(
  values: readonly number[],
  rule: ThresholdRuleResponse | null,
  plausible: RangeResponse,
): [number, number] {
  const limits = (rule?.bands ?? []).map((band) => toNumber(band.limit));
  const all = [...values, ...limits];
  const low = Math.min(...all);
  const high = Math.max(...all);
  const margin = Math.max((high - low) * 0.1, 1);
  return [
    Math.max(low - margin, toNumber(plausible.minimum)),
    Math.min(high + margin, toNumber(plausible.maximum)),
  ];
}

/** About `count` round values within `[low, high]` for the axis labels: steps of 1, 2 or 5 times a power of ten. */
export function niceTicks(low: number, high: number, count = 4): number[] {
  if (!(high > low)) {
    return [low];
  }
  const rough = (high - low) / count;
  const power = 10 ** Math.floor(Math.log10(rough));
  const step =
    [1, 2, 5, 10].map((factor) => factor * power).find((s) => s >= rough) ??
    10 * power;
  const ticks: number[] = [];
  for (
    let tick = Math.ceil(low / step) * step;
    tick <= high + step * 1e-9;
    tick += step
  ) {
    // Rounded to the step's precision, so 0.1 + 0.2 reads 0.3.
    ticks.push(
      Number(tick.toFixed(Math.max(0, -Math.floor(Math.log10(step))))),
    );
  }
  return ticks;
}

const hour = 60 * 60 * 1000;

/** The steps the time axis may take, in hours: 6 and 12 hours, 1 and 2 days, a week. */
const timeSteps = [6, 12, 24, 48, 168];

/** The most labels the time axis has room for. */
const maxTimeTicks = 7;

/**
 * The time axis ticks of the window `[from, to]`: whole steps of 6 or 12 hours, days or weeks (UTC, so a day tick is
 * midnight UTC), the smallest step that gives at most 7 ticks. `withHours` says whether the labels need the hour.
 */
export function timeTicks(
  from: number,
  to: number,
): { ticks: number[]; withHours: boolean } {
  const span = (to - from) / hour;
  const step =
    timeSteps.find((hours) => span / hours <= maxTimeTicks) ?? span / 4;
  const ticks: number[] = [];
  for (
    let tick = Math.ceil(from / (step * hour)) * step * hour;
    tick <= to;
    tick += step * hour
  ) {
    ticks.push(tick);
  }
  return { ticks, withHours: step < 24 };
}

/** The part of the value axis a band covers that no more severe band covers: what the chart shades. */
export interface BandRegion {
  band: ThresholdBandResponse;
  severity: Severity;
  /** The region's lower and upper value, within the domain. */
  low: number;
  high: number;
}

/**
 * The regions to shade for the bands of a rule within `domain`. Bands nest (Medium above 140, High above 160, Critical
 * above 180), so each band is shaded only from its limit to the next, more severe limit in the same direction: above
 * 140 to 160 Medium, 160 to 180 High, from 180 up Critical. A band whose limit is outside the domain is left out.
 */
export function bandRegions(
  rule: ThresholdRuleResponse | null,
  [low, high]: readonly [number, number],
): BandRegion[] {
  const bands = rule?.bands ?? [];
  const above = bands
    .filter((band) => band.direction === "above")
    .toSorted((a, b) => toNumber(a.limit) - toNumber(b.limit));
  const below = bands
    .filter((band) => band.direction === "below")
    .toSorted((a, b) => toNumber(b.limit) - toNumber(a.limit));
  const regions: BandRegion[] = [];
  above.forEach((band, index) => {
    const start = toNumber(band.limit);
    const next = above[index + 1];
    const end = next === undefined ? high : toNumber(next.limit);
    if (start < high) {
      regions.push({
        band,
        severity: band.severity,
        low: Math.max(start, low),
        high: Math.min(end, high),
      });
    }
  });
  below.forEach((band, index) => {
    const end = toNumber(band.limit);
    const next = below[index + 1];
    const start = next === undefined ? low : toNumber(next.limit);
    if (end > low) {
      regions.push({
        band,
        severity: band.severity,
        low: Math.max(start, low),
        high: Math.min(end, high),
      });
    }
  });
  return regions;
}
