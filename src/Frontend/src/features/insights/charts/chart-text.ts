import {
  alertSeverities,
  alertTotals,
  busiestDay,
  formatDay,
  formatPercent,
  plural,
} from "@/features/insights/charts/chart-data";
import type {
  AlertDay,
  ChartSeverity,
  SlaDay,
  WorkloadRow,
} from "@/features/insights/charts/chart-data";
import type { ChartSeries } from "@/features/insights/charts/chart-series";

/**
 * The series of each dashboard chart and the charts in words: the text summaries are the charts' accessible
 * descriptions (WCAG 1.1.1), stating the totals and what stands out, so the drawing is never the only way to read them.
 */

/** Alerts per day, bottom up: the most severe on the axis. Neighbours alternate solid and hatched. */
export const alertSeries: readonly ChartSeries<ChartSeverity>[] = [
  {
    key: "critical",
    label: "Critical",
    fill: "fill-status-critical",
    hatched: false,
  },
  { key: "high", label: "High", fill: "fill-status-high", hatched: true },
  {
    key: "medium",
    label: "Medium",
    fill: "fill-status-medium",
    hatched: false,
  },
  { key: "low", label: "Low", fill: "fill-status-info", hatched: true },
];

/** Task SLA, bottom up: on time (solid) under late (hatched). */
export const slaSeries: readonly ChartSeries<"onTime" | "late">[] = [
  {
    key: "onTime",
    label: "Completed on time",
    fill: "fill-status-success",
    hatched: false,
  },
  {
    key: "late",
    label: "Completed late",
    fill: "fill-status-critical",
    hatched: true,
  },
];

/** Workload, left to right: the overdue tasks (hatched) first, then the rest of the open ones. */
export const workloadSeries: readonly ChartSeries<"overdue" | "onTrack">[] = [
  {
    key: "overdue",
    label: "Overdue",
    fill: "fill-status-critical",
    hatched: true,
  },
  {
    key: "onTrack",
    label: "Not overdue",
    fill: "fill-chart-1",
    hatched: false,
  },
];

/** Alerts per day in words: the alerts raised by severity, the busiest day, and what was done about alerts. */
export function describeAlertDays(
  days: readonly AlertDay[],
  rangeLabel: string,
): string {
  const totals = alertTotals(days);
  if (totals.totalRaised === 0) {
    return `No alerts were raised in the last ${rangeLabel}.`;
  }
  const bySeverity = alertSeverities
    .filter((severity) => totals.raised[severity] > 0)
    .map((severity) => `${String(totals.raised[severity])} ${severity}`)
    .join(", ");
  const parts = [
    `${plural(totals.totalRaised, "alert")} raised in the last ${rangeLabel}: ${bySeverity}.`,
  ];
  const busiest = busiestDay(days);
  if (busiest !== undefined && days.length > 1) {
    parts.push(
      `Busiest day: ${formatDay(busiest.day)}, with ${String(busiest.totalRaised)}.`,
    );
  }
  parts.push(
    `Over the same days, ${String(totals.acknowledged)} acknowledged, ${String(totals.escalated)} escalated and ${String(totals.resolved)} resolved.`,
  );
  return parts.join(" ");
}

/** Task SLA in words: the tasks completed, how many on time and late, and the day with the most late ones. */
export function describeSla(
  days: readonly SlaDay[],
  rate: number | null,
  rangeLabel: string,
): string {
  const onTime = days.reduce((sum, entry) => sum + entry.onTime, 0);
  const late = days.reduce((sum, entry) => sum + entry.late, 0);
  if (rate === null || onTime + late === 0) {
    return `No tasks were completed in the last ${rangeLabel}, so there is no compliance rate yet.`;
  }
  const parts = [
    `${formatPercent(rate)} of the ${plural(onTime + late, "task")} completed in the last ${rangeLabel} met their due time: ${String(onTime)} on time, ${String(late)} late.`,
  ];
  const worst = days.reduce<SlaDay | undefined>(
    (found, entry) => (entry.late > (found?.late ?? 0) ? entry : found),
    undefined,
  );
  if (worst !== undefined) {
    parts.push(
      `Most late in a day: ${String(worst.late)}, on ${formatDay(worst.day)}.`,
    );
  }
  return parts.join(" ");
}

/** The workload in words: the open and overdue tasks, across how many assignees, the busiest, and the unassigned. */
export function describeWorkload(rows: readonly WorkloadRow[]): string {
  const open = rows.reduce((sum, row) => sum + row.open, 0);
  if (open === 0) {
    return "No open tasks: nobody has work waiting.";
  }
  const overdue = rows.reduce((sum, row) => sum + row.overdue, 0);
  const assigned = rows.filter((row) => row.assigneeUserId !== null);
  const unassigned = rows.find((row) => row.assigneeUserId === null);
  const parts = [`${plural(open, "open task")}, ${String(overdue)} overdue.`];
  const busiest = assigned[0];
  if (busiest !== undefined) {
    parts.push(
      `${plural(assigned.length, "assignee")}; the busiest is ${busiest.label === "You" ? "you" : busiest.label}, with ${String(busiest.open)} open and ${String(busiest.overdue)} overdue.`,
    );
  }
  if (unassigned !== undefined) {
    parts.push(
      `${String(unassigned.open)} unassigned, ${String(unassigned.overdue)} of them overdue.`,
    );
  }
  return parts.join(" ");
}
