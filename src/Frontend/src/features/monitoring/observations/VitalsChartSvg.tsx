import { formatAxisTime } from "@/features/monitoring/components/format";
import {
  formatValue,
  severityLabels,
  toNumber,
} from "@/features/monitoring/components/grading";
import type { GradedReading } from "@/features/monitoring/components/grading";
import { ReadingMark } from "@/features/monitoring/components/ReadingMark";
import {
  severityBandFills,
  severityFills,
  severityStrokes,
} from "@/features/monitoring/components/severity-styles";
import {
  bandRegions,
  chartBox,
  linearScale,
  niceTicks,
  plotArea,
  timeTicks,
  valueDomain,
} from "@/features/monitoring/observations/chart-geometry";
import type { BandRegion } from "@/features/monitoring/observations/chart-geometry";
import type { ObservationTypeResponse } from "@/shared/api/generated/monitoring";

interface VitalsChartSvgProps {
  type: ObservationTypeResponse;
  /** The readings with their grades, newest first. */
  graded: readonly GradedReading[];
  /** The window the time axis spans (milliseconds since the epoch). */
  from: number;
  to: number;
  /** The id of the chart's title (its accessible name) and of its text summary (its description). */
  titleId: string;
  summaryId: string;
}

/**
 * The drawing of a vitals chart: a line through the readings over time, on the type's threshold bands. A custom SVG
 * (see the README, "Charts"). It is one image to assistive technology (`role="img"`), named by the chart's title and
 * described by its text summary; the readings themselves are in the chart's table.
 *
 * Each band is shaded in its severity's muted colour, with a dashed line at its limit and a text label ("High > 120")
 * beside the line in the right margin, and each abnormal reading has its severity's shape and colour (`ReadingMark`).
 */
export function VitalsChartSvg({
  type,
  graded,
  from,
  to,
  titleId,
  summaryId,
}: VitalsChartSvgProps) {
  const domain = valueDomain(
    graded.map((item) => item.value),
    type.thresholdRule,
    type.plausibleRange,
  );
  const y = linearScale(domain, plotArea.bottom, plotArea.top);
  // A reading may be up to 5 minutes ahead of the clock (the API's allowance): the axis then ends at it.
  const latest = Math.max(
    to,
    ...graded.map((item) => Date.parse(item.reading.effectiveAt)),
  );
  const x = linearScale([from, latest], plotArea.left, plotArea.right);
  const points = graded.toReversed().map((item) => ({
    item,
    x: x(Date.parse(item.reading.effectiveAt)),
    y: y(item.value),
  }));
  const time = timeTicks(from, latest);

  return (
    <svg
      viewBox={`0 0 ${String(chartBox.width)} ${String(chartBox.height)}`}
      role="img"
      aria-labelledby={titleId}
      aria-describedby={summaryId}
      className="h-auto w-full overflow-visible text-[11px]"
    >
      {bandRegions(type.thresholdRule, domain).map((region) => (
        <Band
          key={`${region.band.direction}-${String(region.band.limit)}`}
          region={region}
          y={y}
        />
      ))}
      {niceTicks(...domain).map((tick) => (
        <g key={tick}>
          <line
            x1={plotArea.left}
            x2={plotArea.right}
            y1={y(tick)}
            y2={y(tick)}
            className="stroke-border"
          />
          <text
            x={plotArea.left - 6}
            y={y(tick)}
            dy="0.32em"
            textAnchor="end"
            className="fill-muted-foreground"
          >
            {formatValue(tick)}
          </text>
        </g>
      ))}
      {time.ticks.map((tick) => (
        <text
          key={tick}
          x={x(tick)}
          y={chartBox.height - 8}
          textAnchor={
            x(tick) - plotArea.left < 24
              ? "start"
              : plotArea.right - x(tick) < 24
                ? "end"
                : "middle"
          }
          className="fill-muted-foreground"
        >
          {formatAxisTime(tick, time.withHours)}
        </text>
      ))}
      {points.length > 1 && (
        <path
          d={points
            .map(
              (point, index) =>
                `${index === 0 ? "M" : "L"}${point.x.toFixed(1)},${point.y.toFixed(1)}`,
            )
            .join(" ")}
          className="fill-none stroke-chart-1 stroke-[1.5]"
        />
      )}
      {points.map(({ item, x: cx, y: cy }) => (
        <ReadingMark
          key={item.reading.id}
          x={cx}
          y={cy}
          severity={item.grade?.severity ?? null}
        />
      ))}
    </svg>
  );
}

function Band({
  region,
  y,
}: {
  region: BandRegion;
  y: (value: number) => number;
}) {
  const { band, severity } = region;
  const top = y(region.high);
  const bottom = y(region.low);
  const limitY = band.direction === "above" ? bottom : top;
  const label = `${severityLabels[severity]} ${band.direction === "above" ? ">" : "<"} ${formatValue(toNumber(band.limit))}`;
  return (
    <g data-band-severity={severity}>
      <rect
        x={plotArea.left}
        y={top}
        width={plotArea.right - plotArea.left}
        height={Math.max(bottom - top, 0)}
        className={severityBandFills[severity]}
      />
      <line
        x1={plotArea.left}
        x2={plotArea.right}
        y1={limitY}
        y2={limitY}
        strokeDasharray="4 3"
        className={severityStrokes[severity]}
      />
      <text
        x={plotArea.right + 6}
        y={limitY}
        dy="0.32em"
        className={`font-medium ${severityFills[severity]}`}
      >
        {label}
      </text>
    </g>
  );
}
