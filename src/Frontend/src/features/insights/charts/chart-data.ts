import type {
  AlertStatsResponse,
  CoordinatorWorkload,
  TaskSlaResponse,
} from "@/shared/api/generated/insights";

/**
 * The dashboard charts' data, kept apart from the drawing so it can be tested on its own: the API's rows turned into
 * one entry per day or per assignee, the totals the text summaries state, and the count axis. Pure functions.
 */

/** The API's integers arrive as `number | string` (`int32` in the OpenAPI document): a number. */
export function toCount(value: number | string | null | undefined): number {
  if (value === null || value === undefined) {
    return 0;
  }
  const count = typeof value === "number" ? value : Number(value);
  return Number.isFinite(count) ? count : 0;
}

/** The alert severities, most severe first: the order of the stacks (bottom up), the key and the table. */
export const alertSeverities = ["critical", "high", "medium", "low"] as const;

export type ChartSeverity = (typeof alertSeverities)[number];

export const severityLabels: Record<ChartSeverity, string> = {
  critical: "Critical",
  high: "High",
  medium: "Medium",
  low: "Low",
};

/** One UTC day of the alerts chart: the alerts raised that day by severity, and what happened to alerts that day. */
export interface AlertDay {
  day: string;
  raised: Record<ChartSeverity, number>;
  totalRaised: number;
  acknowledged: number;
  escalated: number;
  resolved: number;
}

function emptyAlertDay(day: string): AlertDay {
  return {
    day,
    raised: { critical: 0, high: 0, medium: 0, low: 0 },
    totalRaised: 0,
    acknowledged: 0,
    escalated: 0,
    resolved: 0,
  };
}

/** The API's rows (one per day and severity) as one entry per day, oldest first. */
export function alertDays(response: AlertStatsResponse): AlertDay[] {
  const days = new Map<string, AlertDay>();
  for (const row of response.days) {
    const entry = days.get(row.day) ?? emptyAlertDay(row.day);
    days.set(row.day, entry);
    if (row.severity !== null) {
      const raised = toCount(row.raised);
      entry.raised[row.severity] += raised;
      entry.totalRaised += raised;
    }
    entry.acknowledged += toCount(row.acknowledged);
    entry.escalated += toCount(row.escalated);
    entry.resolved += toCount(row.resolved);
  }
  return [...days.values()].toSorted((a, b) => a.day.localeCompare(b.day));
}

/** The totals of a range of alert days. */
export function alertTotals(days: readonly AlertDay[]): Omit<AlertDay, "day"> {
  const totals: Omit<AlertDay, "day"> = {
    raised: { critical: 0, high: 0, medium: 0, low: 0 },
    totalRaised: 0,
    acknowledged: 0,
    escalated: 0,
    resolved: 0,
  };
  for (const entry of days) {
    for (const severity of alertSeverities) {
      totals.raised[severity] += entry.raised[severity];
    }
    totals.totalRaised += entry.totalRaised;
    totals.acknowledged += entry.acknowledged;
    totals.escalated += entry.escalated;
    totals.resolved += entry.resolved;
  }
  return totals;
}

/** The day with the most alerts raised (the earliest of equals), or `undefined` when none was raised. */
export function busiestDay(days: readonly AlertDay[]): AlertDay | undefined {
  return days.reduce<AlertDay | undefined>(
    (busiest, entry) =>
      entry.totalRaised > (busiest?.totalRaised ?? 0) ? entry : busiest,
    undefined,
  );
}

/** One UTC day of the SLA chart: the tasks completed that day by their due time, and after it. */
export interface SlaDay {
  day: string;
  onTime: number;
  late: number;
}

/** The API's days, oldest first. */
export function slaDays(response: TaskSlaResponse): SlaDay[] {
  return response.days
    .map((entry) => ({
      day: entry.day,
      onTime: toCount(entry.completedOnTime),
      late: toCount(entry.completedLate),
    }))
    .toSorted((a, b) => a.day.localeCompare(b.day));
}

/** The compliance rate as a share (0 to 1), or `null` when no task was completed in the range. */
export function complianceRate(response: TaskSlaResponse): number | null {
  return response.complianceRate === null
    ? null
    : toCount(response.complianceRate);
}

/** A share as a whole percentage: "87 %". */
export function formatPercent(share: number): string {
  return `${String(Math.round(share * 100))} %`;
}

/** One assignee's row of the workload chart. */
export interface WorkloadRow {
  /** The assignee's user id, or `null` for the unassigned tasks. */
  assigneeUserId: string | null;
  /** How the chart names the row: "You", "Unassigned", or the start of the user id. */
  label: string;
  /** The full name for the table and assistive technology: "You", "Unassigned" or the whole user id. */
  fullLabel: string;
  open: number;
  overdue: number;
}

/** The length of a user id's start that names a row: enough to tell the demo's users apart. */
const shortIdLength = 8;

/**
 * The workload in the API's order (the busiest first, the unassigned last). There is no user directory yet, so an
 * assignee is named by its user id; the signed-in user's own row (`subject`) is "You".
 */
export function workloadRows(
  items: readonly CoordinatorWorkload[],
  subject: string,
): WorkloadRow[] {
  return items.map((item) => {
    const id = item.assigneeUserId;
    const fullLabel =
      id === null ? "Unassigned" : id === subject ? "You" : `User ${id}`;
    const label =
      id !== null && id !== subject && id.length > shortIdLength
        ? `User ${id.slice(0, shortIdLength)}…`
        : fullLabel;
    return {
      assigneeUserId: id,
      label,
      fullLabel,
      open: toCount(item.openTasks),
      overdue: toCount(item.overdueTasks),
    };
  });
}

const dayFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  timeZone: "UTC",
});

const fullDayFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  year: "numeric",
  timeZone: "UTC",
});

/** A UTC date for an axis: "4 Dec". */
export function formatShortDay(date: string): string {
  return dayFormat.format(Date.parse(`${date}T00:00:00Z`));
}

/** A UTC date in full: "4 Dec 2026". */
export function formatDay(date: string): string {
  return fullDayFormat.format(Date.parse(`${date}T00:00:00Z`));
}

/** A count with its noun: "1 alert", "3 alerts". */
export function plural(count: number, noun: string, nouns = `${noun}s`) {
  return `${String(count)} ${count === 1 ? noun : nouns}`;
}
