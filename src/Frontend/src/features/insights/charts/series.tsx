import { useId } from "react";
import {
  seriesFill,
  seriesPatternId,
} from "@/features/insights/charts/chart-series";
import type { ChartSeries } from "@/features/insights/charts/chart-series";

/** The patterns of a chart's hatched series, for its `<defs>`: the series' fill crossed by thin lines of the card colour. */
export function SeriesPatterns({
  chartId,
  series,
}: {
  chartId: string;
  series: readonly ChartSeries[];
}) {
  return (
    <defs>
      {series
        .filter((entry) => entry.hatched)
        .map((entry) => (
          <pattern
            key={entry.key}
            id={seriesPatternId(chartId, entry.key)}
            width="5"
            height="5"
            patternUnits="userSpaceOnUse"
            patternTransform="rotate(45)"
          >
            <rect width="5" height="5" className={entry.fill} />
            <line
              x1="0"
              y1="0"
              x2="0"
              y2="5"
              strokeWidth="1.5"
              className="stroke-card"
            />
          </pattern>
        ))}
    </defs>
  );
}

/** A series' swatch in a chart's key: a small square in its fill and texture. */
export function SeriesSwatch({ entry }: { entry: ChartSeries }) {
  const id = useId();
  return (
    <svg
      aria-hidden="true"
      viewBox="0 0 12 12"
      className="size-3 shrink-0 overflow-visible"
    >
      <SeriesPatterns chartId={id} series={[entry]} />
      <rect width="12" height="12" rx="2" {...seriesFill(id, entry)} />
    </svg>
  );
}

/** A chart's key: each series' swatch and name, in the stack's order. */
export function ChartKey({
  label,
  series,
}: {
  /** The key's accessible name: "Alerts per day chart key". */
  label: string;
  series: readonly ChartSeries[];
}) {
  return (
    <ul
      aria-label={label}
      className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground"
    >
      {series.map((entry) => (
        <li key={entry.key} className="flex items-center gap-1.5">
          <SeriesSwatch entry={entry} />
          {entry.label}
        </li>
      ))}
    </ul>
  );
}
