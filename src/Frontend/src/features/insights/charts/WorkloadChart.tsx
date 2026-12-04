import { useId } from "react";
import { countAxis } from "@/features/insights/charts/bar-geometry";
import type { WorkloadRow } from "@/features/insights/charts/chart-data";
import { ChartFigure } from "@/features/insights/charts/ChartFigure";
import { seriesFill } from "@/features/insights/charts/chart-series";
import {
  describeWorkload,
  workloadSeries,
} from "@/features/insights/charts/chart-text";
import { ChartKey, SeriesPatterns } from "@/features/insights/charts/series";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

/** The most assignees the drawing shows: the busiest ones, plus the unassigned row. The table lists every one. */
const workloadChartRows = 10;

interface WorkloadChartProps {
  /** The rows in the API's order: the busiest first, the unassigned last (`workloadRows`). */
  rows: readonly WorkloadRow[];
  defaultShowTable?: boolean;
}

/**
 * Workload by coordinator (`GET workload`): a horizontal bar per assignee of their open tasks, the overdue ones first,
 * each labelled with its numbers in words, with its key, its summary and its table. There is no user directory yet, so
 * an assignee is the start of a user id, and the signed-in user is "You".
 */
export function WorkloadChart({ rows, defaultShowTable }: WorkloadChartProps) {
  const id = useId();
  const empty = rows.every((row) => row.open === 0);
  const assigned = rows.filter((row) => row.assigneeUserId !== null);
  const shown = [
    ...assigned.slice(0, workloadChartRows),
    ...rows.filter((row) => row.assigneeUserId === null),
  ];
  const hidden = assigned.length - Math.min(assigned.length, workloadChartRows);
  return (
    <ChartFigure
      titleId={`${id}-title`}
      summaryId={`${id}-summary`}
      title="Workload by coordinator"
      summary={describeWorkload(rows)}
      tableName="open tasks per assignee"
      defaultShowTable={defaultShowTable}
      table={empty ? undefined : <WorkloadTable rows={rows} />}
    >
      {!empty && (
        <>
          <WorkloadBarsSvg
            chartId={id}
            titleId={`${id}-title`}
            summaryId={`${id}-summary`}
            rows={shown}
          />
          {hidden > 0 && (
            <p className="text-xs text-muted-foreground">
              The chart shows the {workloadChartRows} busiest assignees; the
              table lists {hidden} more.
            </p>
          )}
          <ChartKey label="Workload chart key" series={workloadSeries} />
        </>
      )}
    </ChartFigure>
  );
}

const width = 640;
const labelWidth = 120;
const valueWidth = 120;
const rowHeight = 26;
const barHeight = 16;

function WorkloadBarsSvg({
  chartId,
  titleId,
  summaryId,
  rows,
}: {
  chartId: string;
  titleId: string;
  summaryId: string;
  rows: readonly WorkloadRow[];
}) {
  const axis = countAxis(Math.max(0, ...rows.map((row) => row.open)));
  const left = labelWidth + 8;
  const right = width - valueWidth;
  const x = (value: number) => left + (value / axis.max) * (right - left);
  const height = rows.length * rowHeight + 4;
  const [overdue, onTrack] = workloadSeries;
  return (
    <svg
      viewBox={`0 0 ${String(width)} ${String(height)}`}
      role="img"
      aria-labelledby={titleId}
      aria-describedby={summaryId}
      className="h-auto w-full max-w-3xl overflow-visible text-[11px]"
    >
      <SeriesPatterns chartId={chartId} series={workloadSeries} />
      <line
        x1={left}
        x2={left}
        y1={0}
        y2={height}
        className="stroke-muted-foreground"
      />
      {rows.map((row, index) => {
        const y = index * rowHeight + (rowHeight - barHeight) / 2;
        const middle = y + barHeight / 2;
        return (
          <g key={row.assigneeUserId ?? "unassigned"}>
            <text
              x={labelWidth}
              y={middle}
              dy="0.32em"
              textAnchor="end"
              className={
                row.label === "You"
                  ? "fill-foreground font-medium"
                  : "fill-muted-foreground"
              }
            >
              {row.label}
            </text>
            {overdue !== undefined && row.overdue > 0 && (
              <rect
                x={left}
                y={y}
                width={x(row.overdue) - left}
                height={barHeight}
                {...seriesFill(chartId, overdue)}
              />
            )}
            {onTrack !== undefined && row.open > row.overdue && (
              <rect
                x={x(row.overdue)}
                y={y}
                width={x(row.open) - x(row.overdue)}
                height={barHeight}
                {...seriesFill(chartId, onTrack)}
              />
            )}
            <text
              x={x(row.open) + 6}
              y={middle}
              dy="0.32em"
              className="fill-foreground tabular-nums"
            >
              {row.open} open
              {row.overdue > 0 ? `, ${String(row.overdue)} overdue` : ""}
            </text>
          </g>
        );
      })}
    </svg>
  );
}

const numberCell = "text-right tabular-nums";

/** Every assignee, in the API's order (the busiest first, the unassigned last), with the whole user id. */
function WorkloadTable({ rows }: { rows: readonly WorkloadRow[] }) {
  return (
    <Table>
      <TableCaption>Open tasks per assignee, the busiest first</TableCaption>
      <TableHeader>
        <TableRow>
          <TableHead>Assignee</TableHead>
          <TableHead className={numberCell}>Open</TableHead>
          <TableHead className={numberCell}>Overdue</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {rows.map((row) => (
          <TableRow key={row.assigneeUserId ?? "unassigned"}>
            <TableHead scope="row" className="font-normal">
              {row.fullLabel}
            </TableHead>
            <TableCell className={numberCell}>{row.open}</TableCell>
            <TableCell className={numberCell}>{row.overdue}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
