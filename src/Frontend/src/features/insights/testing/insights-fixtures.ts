// Test-only: synthetic insights data for the dashboard's tests and stories (#87). Every figure is made up; the user
// ids are the demo personas' subjects or obviously synthetic GUIDs.
import type {
  AlertStatsResponse,
  CoordinatorWorkload,
  DashboardSummary,
  TaskSlaResponse,
  WorkloadResponse,
} from "@/shared/api/generated/insights";

/** The instant the fixtures are written against: their days count back from it. */
export const insightsFixtureNow = "2026-12-04T09:30:00.000Z";

/** Cora's subject (the demo personas): her row of the workload is "You" when she is signed in. */
export const coraSubject = "synthetic-persona-cora";

const dayMs = 24 * 60 * 60 * 1000;

/** The UTC date `daysAgo` days before `now` (the fixtures' instant by default): `2026-12-01`. */
export function fixtureDay(daysAgo: number, now = insightsFixtureNow): string {
  return new Date(Date.parse(now) - daysAgo * dayMs).toISOString().slice(0, 10);
}

/** Every UTC date from `from` to `to`, both included. */
export function daysBetween(from: string, to: string): string[] {
  const days: string[] = [];
  for (
    let time = Date.parse(`${from}T00:00:00Z`);
    time <= Date.parse(`${to}T00:00:00Z`);
    time += dayMs
  ) {
    days.push(new Date(time).toISOString().slice(0, 10));
  }
  return days;
}

/** The key figures of a busy demo day: a critical alert, overdue tasks, a missed milestone and cases at risk. */
export const sampleDashboard: DashboardSummary = {
  asOf: insightsFixtureNow,
  activeCases: 7,
  openAlerts: {
    total: 4,
    critical: 1,
    high: 1,
    medium: 2,
    low: 0,
    escalated: 1,
  },
  tasks: { open: 9, overdue: 2, unassigned: 3 },
  missedMilestones: 1,
  upcomingAppointments: 3,
  readmissionRisk: {
    windowDays: 30,
    casesInWindow: 6,
    atRiskCases: 2,
    readmittedCases: 1,
  },
};

/** The key figures of a fresh database: insights has consumed no event yet, so every count is zero. */
export function emptyDashboard(asOf = insightsFixtureNow): DashboardSummary {
  return {
    asOf,
    activeCases: 0,
    openAlerts: {
      total: 0,
      critical: 0,
      high: 0,
      medium: 0,
      low: 0,
      escalated: 0,
    },
    tasks: { open: 0, overdue: 0, unassigned: 0 },
    missedMilestones: 0,
    upcomingAppointments: 0,
    readmissionRisk: {
      windowDays: 30,
      casesInWindow: 0,
      atRiskCases: 0,
      readmittedCases: 0,
    },
  };
}

type Severity = "critical" | "high" | "medium" | "low";

/** What happened to alerts of one severity on one day. */
export interface AlertDayActivity {
  raised: number;
  acknowledged?: number;
  escalated?: number;
  resolved?: number;
}

/** Alert activity by UTC date and severity; the days and severities left out had none. */
export type AlertActivity = Record<
  string,
  Partial<Record<Severity, AlertDayActivity>>
>;

const severities: readonly Severity[] = ["low", "medium", "high", "critical"];

/** The API's answer for the days `from` to `to`: a row per day and severity, zeros included, as the API pads them. */
export function buildAlertStats(
  from: string,
  to: string,
  activity: AlertActivity = {},
): AlertStatsResponse {
  return {
    from,
    to,
    days: daysBetween(from, to).flatMap((day) =>
      severities.map((severity) => {
        const entry = activity[day]?.[severity];
        return {
          day,
          severity,
          raised: entry?.raised ?? 0,
          acknowledged: entry?.acknowledged ?? 0,
          escalated: entry?.escalated ?? 0,
          resolved: entry?.resolved ?? 0,
        };
      }),
    ),
  };
}

/** A week of alerts before the fixtures' instant: 12 raised, 2 critical, the busiest day 2 days ago with 5. */
export const sampleAlertActivity: AlertActivity = {
  [fixtureDay(0)]: {
    critical: { raised: 1, escalated: 1 },
    medium: { raised: 1 },
  },
  [fixtureDay(1)]: {
    high: { raised: 1, acknowledged: 1 },
    low: { raised: 1, resolved: 1 },
  },
  [fixtureDay(2)]: {
    critical: { raised: 1, acknowledged: 1, resolved: 1 },
    high: { raised: 2, acknowledged: 2, resolved: 1 },
    medium: { raised: 2, resolved: 2 },
  },
  [fixtureDay(4)]: {
    medium: { raised: 1, acknowledged: 1 },
    low: { raised: 1 },
  },
  [fixtureDay(6)]: { high: { raised: 1, resolved: 1 } },
};

/** Alerts on every one of `days` days, from a fixed pattern: a busy quarter for the "many" stories. */
export function busyAlertActivity(days: number): AlertActivity {
  const activity: AlertActivity = {};
  for (let index = 0; index < days; index += 1) {
    activity[fixtureDay(index)] = {
      critical: {
        raised: index % 7 === 0 ? 2 : index % 3 === 0 ? 1 : 0,
        escalated: index % 7 === 0 ? 1 : 0,
      },
      high: { raised: (index * 5) % 4, acknowledged: (index * 5) % 3 },
      medium: { raised: (index * 7) % 5, resolved: (index * 3) % 4 },
      low: { raised: index % 2, resolved: index % 2 },
    };
  }
  return activity;
}

/** Tasks completed on time and late by UTC date; the days left out had none. */
export type SlaActivity = Record<string, { onTime: number; late: number }>;

/** The API's answer for the days `from` to `to`: every day, the totals and the rate (`null` with none completed). */
export function buildTaskSla(
  from: string,
  to: string,
  activity: SlaActivity = {},
): TaskSlaResponse {
  const days = daysBetween(from, to).map((day) => ({
    day,
    completedOnTime: activity[day]?.onTime ?? 0,
    completedLate: activity[day]?.late ?? 0,
  }));
  const onTime = days.reduce((sum, day) => sum + day.completedOnTime, 0);
  const late = days.reduce((sum, day) => sum + day.completedLate, 0);
  return {
    from,
    to,
    completedOnTime: onTime,
    completedLate: late,
    complianceRate: onTime + late === 0 ? null : onTime / (onTime + late),
    days,
  };
}

/** A week of completed tasks: 10 on time and 2 late (83 %), the 2 late ones on one day. */
export const sampleSlaActivity: SlaActivity = {
  [fixtureDay(0)]: { onTime: 2, late: 0 },
  [fixtureDay(1)]: { onTime: 3, late: 2 },
  [fixtureDay(3)]: { onTime: 4, late: 0 },
  [fixtureDay(5)]: { onTime: 1, late: 0 },
};

/** Completed tasks on every one of `days` days, from a fixed pattern. */
export function busySlaActivity(days: number): SlaActivity {
  const activity: SlaActivity = {};
  for (let index = 0; index < days; index += 1) {
    activity[fixtureDay(index)] = {
      onTime: 3 + (index % 5),
      late: index % 4 === 0 ? 2 : index % 3 === 0 ? 1 : 0,
    };
  }
  return activity;
}

/**
 * A synthetic user id (not a persona), random-looking like the identity provider's: `fd58f362-0000-4000-8000-0000000a0002`
 * for `0xa0002`. The first part is a hash of the index, so the chart's short labels ("User fd58f362…") differ.
 */
export function syntheticUserId(index: number): string {
  const head = (Math.imul(index, 2654435761) >>> 0).toString(16);
  return `${head.padStart(8, "0")}-0000-4000-8000-${index.toString(16).padStart(12, "0")}`;
}

/** The workload as the API orders it: the busiest first, the unassigned last. Cora has some of the work. */
export const sampleWorkloadItems: CoordinatorWorkload[] = [
  { assigneeUserId: syntheticUserId(0xa0002), openTasks: 5, overdueTasks: 2 },
  { assigneeUserId: coraSubject, openTasks: 4, overdueTasks: 1 },
  { assigneeUserId: syntheticUserId(0xa0003), openTasks: 2, overdueTasks: 0 },
  { assigneeUserId: null, openTasks: 3, overdueTasks: 1 },
];

/** `count` assignees, the busiest first, then the unassigned. */
export function manyWorkloadItems(count: number): CoordinatorWorkload[] {
  return [
    ...Array.from({ length: count }, (_, index) => ({
      assigneeUserId: syntheticUserId(0xb0000 + index),
      openTasks: count + 4 - index,
      overdueTasks: (count - index) % 4,
    })),
    { assigneeUserId: null, openTasks: 6, overdueTasks: 2 },
  ];
}

export function buildWorkload(
  items: CoordinatorWorkload[] = sampleWorkloadItems,
  asOf = insightsFixtureNow,
): WorkloadResponse {
  return { asOf, items };
}
