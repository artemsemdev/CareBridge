/**
 * A data series of a dashboard chart: its name and its look. Colour is never its only cue: every other series of a
 * stack is hatched, so two neighbouring segments differ in texture as well as hue, the key names each one with the same
 * swatch, and the table beside every chart states the numbers in words.
 */
export interface ChartSeries<Key extends string = string> {
  key: Key;
  label: string;
  /** The fill, a design token as a Tailwind class (`fill-status-critical`), so it follows the theme. */
  fill: string;
  /** Diagonal hatching over the fill. */
  hatched: boolean;
}

/** The id of a hatched series' pattern within one chart. */
export function seriesPatternId(chartId: string, key: string): string {
  return `${chartId}-${key}-hatch`;
}

/** The fill attributes of one series' marks: its pattern when hatched, else its token class. */
export function seriesFill(
  chartId: string,
  entry: ChartSeries,
): { fill?: string; className?: string } {
  return entry.hatched
    ? { fill: `url(#${seriesPatternId(chartId, entry.key)})` }
    : { className: entry.fill };
}
