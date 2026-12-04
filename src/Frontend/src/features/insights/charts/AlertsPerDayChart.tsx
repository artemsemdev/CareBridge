import { useId } from "react";
import {
  alertDays,
  alertSeverities,
  alertTotals,
  formatDay,
  formatShortDay,
  severityLabels,
} from "@/features/insights/charts/chart-data";
import type { AlertDay } from "@/features/insights/charts/chart-data";
import { ChartFigure } from "@/features/insights/charts/ChartFigure";
import {
  alertSeries,
  describeAlertDays,
} from "@/features/insights/charts/chart-text";
import { ChartKey } from "@/features/insights/charts/series";
import { StackedBarsSvg } from "@/features/insights/charts/StackedBarsSvg";
import type { AlertStatsResponse } from "@/shared/api/generated/insights";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableFooter,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

interface AlertsPerDayChartProps {
  stats: AlertStatsResponse;
  /** The range in words, for the summary: "30 days". */
  rangeLabel: string;
  defaultShowTable?: boolean;
}

/**
 * Alerts per day (`GET alert-stats`): a bar per UTC day of the range, stacked by severity, with its key, its summary
 * and its table. A range without alerts shows the summary alone.
 */
export function AlertsPerDayChart({
  stats,
  rangeLabel,
  defaultShowTable,
}: AlertsPerDayChartProps) {
  const id = useId();
  const days = alertDays(stats);
  const empty = alertTotals(days).totalRaised === 0;
  return (
    <ChartFigure
      titleId={`${id}-title`}
      summaryId={`${id}-summary`}
      title="Alerts per day"
      summary={describeAlertDays(days, rangeLabel)}
      tableName="alerts per day"
      defaultShowTable={defaultShowTable}
      table={empty ? undefined : <AlertDaysTable days={days} />}
    >
      {!empty && (
        <>
          <StackedBarsSvg
            chartId={id}
            titleId={`${id}-title`}
            summaryId={`${id}-summary`}
            series={alertSeries}
            bars={days.map((entry) => ({
              key: entry.day,
              label: formatShortDay(entry.day),
              values: entry.raised,
            }))}
          />
          <ChartKey label="Alerts per day chart key" series={alertSeries} />
        </>
      )}
    </ChartFigure>
  );
}

const numberCell = "text-right tabular-nums";

/** Every day of the chart, newest first, with the alerts raised by severity and the other changes of that day. */
function AlertDaysTable({ days }: { days: readonly AlertDay[] }) {
  const totals = alertTotals(days);
  return (
    <Table>
      <TableCaption>Alerts per day (UTC), newest first</TableCaption>
      <TableHeader>
        <TableRow>
          <TableHead>Day</TableHead>
          {alertSeverities.map((severity) => (
            <TableHead key={severity} className={numberCell}>
              {severityLabels[severity]}
            </TableHead>
          ))}
          <TableHead className={numberCell}>Raised</TableHead>
          <TableHead className={numberCell}>Acknowledged</TableHead>
          <TableHead className={numberCell}>Escalated</TableHead>
          <TableHead className={numberCell}>Resolved</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {days.toReversed().map((entry) => (
          <TableRow key={entry.day}>
            <TableCell>
              <time dateTime={entry.day}>{formatDay(entry.day)}</time>
            </TableCell>
            {alertSeverities.map((severity) => (
              <TableCell key={severity} className={numberCell}>
                {entry.raised[severity]}
              </TableCell>
            ))}
            <TableCell className={`${numberCell} font-medium`}>
              {entry.totalRaised}
            </TableCell>
            <TableCell className={numberCell}>{entry.acknowledged}</TableCell>
            <TableCell className={numberCell}>{entry.escalated}</TableCell>
            <TableCell className={numberCell}>{entry.resolved}</TableCell>
          </TableRow>
        ))}
      </TableBody>
      <TableFooter>
        <TableRow>
          <TableHead scope="row">Total</TableHead>
          {alertSeverities.map((severity) => (
            <TableCell key={severity} className={numberCell}>
              {totals.raised[severity]}
            </TableCell>
          ))}
          <TableCell className={numberCell}>{totals.totalRaised}</TableCell>
          <TableCell className={numberCell}>{totals.acknowledged}</TableCell>
          <TableCell className={numberCell}>{totals.escalated}</TableCell>
          <TableCell className={numberCell}>{totals.resolved}</TableCell>
        </TableRow>
      </TableFooter>
    </Table>
  );
}
