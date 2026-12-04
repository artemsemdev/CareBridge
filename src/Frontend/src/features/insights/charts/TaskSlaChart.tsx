import { useId } from "react";
import {
  complianceRate,
  formatDay,
  formatPercent,
  formatShortDay,
  slaDays,
} from "@/features/insights/charts/chart-data";
import type { SlaDay } from "@/features/insights/charts/chart-data";
import { ChartFigure } from "@/features/insights/charts/ChartFigure";
import { describeSla, slaSeries } from "@/features/insights/charts/chart-text";
import { ChartKey } from "@/features/insights/charts/series";
import { StackedBarsSvg } from "@/features/insights/charts/StackedBarsSvg";
import type { TaskSlaResponse } from "@/shared/api/generated/insights";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

interface TaskSlaChartProps {
  sla: TaskSlaResponse;
  /** The range in words, for the summary: "30 days". */
  rangeLabel: string;
  defaultShowTable?: boolean;
}

/**
 * Task SLA compliance (`GET task-sla`): the range's compliance rate as the headline, and a bar per UTC day of the tasks
 * completed that day, on time under late, with its key, its summary and its table. A task's due time is its SLA. A
 * range in which no task was completed has no rate and shows the summary alone.
 */
export function TaskSlaChart({
  sla,
  rangeLabel,
  defaultShowTable,
}: TaskSlaChartProps) {
  const id = useId();
  const days = slaDays(sla);
  const rate = complianceRate(sla);
  const empty = rate === null || days.every((d) => d.onTime + d.late === 0);
  return (
    <ChartFigure
      titleId={`${id}-title`}
      summaryId={`${id}-summary`}
      title="Task SLA compliance"
      headline={
        !empty && (
          <p className="text-2xl font-semibold tabular-nums">
            {formatPercent(rate)}{" "}
            <span className="text-sm font-normal text-muted-foreground">
              on time
            </span>
          </p>
        )
      }
      summary={describeSla(days, rate, rangeLabel)}
      tableName="tasks completed per day"
      defaultShowTable={defaultShowTable}
      table={empty ? undefined : <SlaDaysTable days={days} />}
    >
      {!empty && (
        <>
          <StackedBarsSvg
            chartId={id}
            titleId={`${id}-title`}
            summaryId={`${id}-summary`}
            series={slaSeries}
            bars={days.map((entry) => ({
              key: entry.day,
              label: formatShortDay(entry.day),
              values: { onTime: entry.onTime, late: entry.late },
            }))}
          />
          <ChartKey label="Task SLA chart key" series={slaSeries} />
        </>
      )}
    </ChartFigure>
  );
}

const numberCell = "text-right tabular-nums";

/** Every day of the chart, newest first: the tasks completed on time and late, and that day's share on time. */
function SlaDaysTable({ days }: { days: readonly SlaDay[] }) {
  return (
    <Table>
      <TableCaption>Tasks completed per day (UTC), newest first</TableCaption>
      <TableHeader>
        <TableRow>
          <TableHead>Day</TableHead>
          <TableHead className={numberCell}>On time</TableHead>
          <TableHead className={numberCell}>Late</TableHead>
          <TableHead className={numberCell}>Completed</TableHead>
          <TableHead className={numberCell}>On time (share)</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {days.toReversed().map((entry) => {
          const completed = entry.onTime + entry.late;
          return (
            <TableRow key={entry.day}>
              <TableCell>
                <time dateTime={entry.day}>{formatDay(entry.day)}</time>
              </TableCell>
              <TableCell className={numberCell}>{entry.onTime}</TableCell>
              <TableCell className={numberCell}>{entry.late}</TableCell>
              <TableCell className={numberCell}>{completed}</TableCell>
              <TableCell className={numberCell}>
                {completed === 0
                  ? "None completed"
                  : formatPercent(entry.onTime / completed)}
              </TableCell>
            </TableRow>
          );
        })}
      </TableBody>
    </Table>
  );
}
