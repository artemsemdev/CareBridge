import type { ChartSeries } from "@/features/insights/charts/chart-series";

/** The geometry of the dashboard's bar charts, kept apart from the drawing so it can be tested on its own. */

/** One bar: its axis label and a value per series. */
export interface StackedBar {
  key: string;
  /** The label under the bar, when the axis shows it ("4 Dec"). */
  label: string;
  values: Readonly<Record<string, number>>;
}

/**
 * The count axis of a bar chart: a round maximum at or above `max` and its ticks, about four whole steps of 1, 2 or 5
 * times a power of ten. An empty chart still has an axis from 0 to 1.
 */
export function countAxis(max: number): { max: number; ticks: number[] } {
  const target = Math.max(1, Math.ceil(max));
  const rough = target / 4;
  const power = 10 ** Math.floor(Math.log10(rough));
  const step = Math.max(
    1,
    [1, 2, 5, 10].map((factor) => factor * power).find((s) => s >= rough) ??
      10 * power,
  );
  const top = Math.ceil(target / step) * step;
  const ticks: number[] = [];
  for (let tick = 0; tick <= top; tick += step) {
    ticks.push(tick);
  }
  return { max: top, ticks };
}

/** At most this many labels on the time axis: every n-th bar, counted back from the newest, is labelled. */
const maxAxisLabels = 7;

/** The bars whose label the axis shows: the newest, then every `step`-th one back. */
export function labelledBars(count: number): Set<number> {
  const step = Math.max(1, Math.ceil(count / maxAxisLabels));
  const labelled = new Set<number>();
  for (let index = count - 1; index >= 0; index -= step) {
    labelled.add(index);
  }
  return labelled;
}

/** A bar's segments, bottom up: each series with a value above zero, from where the one below it ends. */
export function stackSegments(
  bar: StackedBar,
  series: readonly ChartSeries[],
): { entry: ChartSeries; start: number; end: number }[] {
  const segments: { entry: ChartSeries; start: number; end: number }[] = [];
  for (const entry of series) {
    const value = bar.values[entry.key] ?? 0;
    if (value > 0) {
      const start = segments.at(-1)?.end ?? 0;
      segments.push({ entry, start, end: start + value });
    }
  }
  return segments;
}
