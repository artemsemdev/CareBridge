import {
  countAxis,
  labelledBars,
  stackSegments,
} from "@/features/insights/charts/bar-geometry";
import type { StackedBar } from "@/features/insights/charts/bar-geometry";
import { seriesFill } from "@/features/insights/charts/chart-series";
import { SeriesPatterns } from "@/features/insights/charts/series";
import type { ChartSeries } from "@/features/insights/charts/chart-series";

interface StackedBarsSvgProps {
  /** The bars, left to right (oldest day first). */
  bars: readonly StackedBar[];
  /** The series, bottom up. */
  series: readonly ChartSeries[];
  /** The id of the chart's title (its accessible name) and of its text summary (its description). */
  titleId: string;
  summaryId: string;
  /** A unique id for the chart's patterns. */
  chartId: string;
}

/** The coordinate system (the SVG `viewBox`); the SVG scales to the width of its container. */
const box = {
  width: 520,
  height: 180,
  top: 10,
  right: 8,
  bottom: 24,
  left: 36,
};
const plot = {
  left: box.left,
  right: box.width - box.right,
  top: box.top,
  bottom: box.height - box.bottom,
};

/**
 * A stacked bar chart drawn as a small custom SVG (README, "Charts"): one bar per category (a day), stacked by series
 * bottom up, on a count axis from zero with round ticks. It is one image to assistive technology (`role="img"`), named by
 * the chart's title and described by its text summary; the numbers themselves are in the chart's table.
 */
export function StackedBarsSvg({
  bars,
  series,
  titleId,
  summaryId,
  chartId,
}: StackedBarsSvgProps) {
  const totals = bars.map((bar) =>
    series.reduce((sum, entry) => sum + (bar.values[entry.key] ?? 0), 0),
  );
  const axis = countAxis(Math.max(0, ...totals));
  const y = (value: number) =>
    plot.bottom - (value / axis.max) * (plot.bottom - plot.top);
  const band = (plot.right - plot.left) / Math.max(1, bars.length);
  const barWidth = Math.max(1, band * 0.7);
  const labelled = labelledBars(bars.length);

  return (
    <svg
      viewBox={`0 0 ${String(box.width)} ${String(box.height)}`}
      role="img"
      aria-labelledby={titleId}
      aria-describedby={summaryId}
      className="h-auto w-full overflow-visible text-[11px]"
    >
      <SeriesPatterns chartId={chartId} series={series} />
      {axis.ticks.map((tick) => (
        <g key={tick}>
          <line
            x1={plot.left}
            x2={plot.right}
            y1={y(tick)}
            y2={y(tick)}
            className={tick === 0 ? "stroke-muted-foreground" : "stroke-border"}
          />
          <text
            x={plot.left - 6}
            y={y(tick)}
            dy="0.32em"
            textAnchor="end"
            className="fill-muted-foreground"
          >
            {tick}
          </text>
        </g>
      ))}
      {bars.map((bar, index) => {
        const x = plot.left + index * band + (band - barWidth) / 2;
        return (
          <g key={bar.key} data-bar={bar.key}>
            {stackSegments(bar, series).map(({ entry, start, end }) => (
              <rect
                key={entry.key}
                data-series={entry.key}
                x={x}
                y={y(end)}
                width={barWidth}
                height={y(start) - y(end)}
                {...seriesFill(chartId, entry)}
              />
            ))}
            {labelled.has(index) && (
              <text
                x={x + barWidth / 2}
                y={box.height - 6}
                textAnchor={
                  index === bars.length - 1 && bars.length > 1
                    ? "end"
                    : "middle"
                }
                className="fill-muted-foreground"
              >
                {bar.label}
              </text>
            )}
          </g>
        );
      })}
    </svg>
  );
}
