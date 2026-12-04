// Test-only: synthetic care tasks (ADR-010) for the work queue's tests and stories, as the Coordination API returns them
// (`TaskResponse`). Times are relative to `taskFixtureNow`, the same fixed clock as the other features' fixtures.
import type {
  CareTaskStatus,
  TaskPriority,
  TaskResponse,
} from "@/shared/api/generated/coordination";

/** The fixtures' clock: 3 December 2026, 10:00 UTC. */
export const taskFixtureNow = "2026-12-03T10:00:00.000Z";

/** Case 1 of the care-management and monitoring fixtures, which their default handlers serve. */
export const taskFixtureCaseId = "019ae0d4-0000-7000-8000-000000000001";

/** The demo personas' subjects (infra/keycloak/carebridge-realm.json). */
export const coraSubject = "synthetic-persona-cora";
export const omarSubject = "synthetic-persona-omar";

const minute = 60_000;

/** A synthetic task id: `019ae1b0-0000-7000-8000-000000000042`. */
export function taskId(n: number): string {
  return `019ae1b0-0000-7000-8000-${String(n).padStart(12, "0")}`;
}

/** A synthetic alert id, as the monitoring fixtures write them. */
export function taskAlertId(n: number): string {
  return `019ae1a0-0000-7000-8000-${String(n).padStart(12, "0")}`;
}

/** The time `minutes` after `taskFixtureNow` (before it when negative), as the API writes it. */
export function minutesFromNow(
  minutes: number,
  now: string = taskFixtureNow,
): string {
  return new Date(Date.parse(now) + minutes * minute).toISOString();
}

/** The SLA of each priority in minutes (`Coordination:Tasks`, README "SLA due dates"). */
const slaMinutes: Record<TaskPriority, number> = {
  urgent: 60,
  high: 240,
  medium: 1440,
  low: 4320,
};

const severityWords: Record<TaskPriority, string> = {
  urgent: "Critical",
  high: "High",
  medium: "Medium",
  low: "Low",
};

/**
 * A task as the API returns it: an open, unassigned alert follow-up of `priority`, opened `openedMinutesAgo` before
 * `taskFixtureNow` and due its priority's SLA later (unless `dueInMinutes` says otherwise), with the API's `overdue`.
 * Overrides replace any field.
 */
export function buildTask(
  n: number,
  {
    priority = "high",
    openedMinutesAgo = 30,
    dueInMinutes,
    ...overrides
  }: Partial<TaskResponse> & {
    openedMinutesAgo?: number;
    dueInMinutes?: number;
  } = {},
): TaskResponse {
  const openedAt = minutesFromNow(-openedMinutesAgo);
  const dueAt = minutesFromNow(
    dueInMinutes ?? slaMinutes[priority] - openedMinutesAgo,
  );
  const status: CareTaskStatus = overrides.status ?? "open";
  return {
    id: taskId(n),
    caseId: taskFixtureCaseId,
    type: "alertFollowUp",
    title: `Review ${severityWords[priority]} threshold alert: threshold.heart-rate`,
    description: "",
    priority,
    status,
    alertId: taskAlertId(n),
    milestoneId: null,
    assigneeId: null,
    assignedAt: null,
    dueAt,
    overdue:
      status !== "completed" &&
      status !== "canceled" &&
      Date.parse(dueAt) <= Date.parse(taskFixtureNow),
    openedAt,
    startedAt: null,
    deferredAt: null,
    completedAt: null,
    completedBy: null,
    canceledAt: null,
    canceledBy: null,
    etag: '"1"',
    ...overrides,
  };
}

/**
 * Cora's work and the team's, in the API's order (earliest due first): an overdue urgent task in progress for Cora, a
 * high task due soon assigned to her, an unassigned medium missed-milestone follow-up, a deferred low task of hers, a
 * manual task assigned to Omar.
 */
export const sampleTasks: readonly TaskResponse[] = [
  buildTask(1, {
    priority: "urgent",
    openedMinutesAgo: 90,
    status: "inProgress",
    title: "Review Critical threshold alert: threshold.oxygen-saturation",
    assigneeId: coraSubject,
    assignedAt: minutesFromNow(-80),
    startedAt: minutesFromNow(-80),
  }),
  buildTask(2, {
    priority: "high",
    openedMinutesAgo: 120,
    assigneeId: coraSubject,
    assignedAt: minutesFromNow(-100),
  }),
  buildTask(3, {
    priority: "medium",
    openedMinutesAgo: 60,
    type: "missedMilestoneFollowUp",
    title: "Follow up on missed milestone",
    milestoneId: "019ae0d4-0000-7000-a000-000000000001",
  }),
  buildTask(4, {
    priority: "low",
    openedMinutesAgo: 600,
    status: "deferred",
    assigneeId: coraSubject,
    assignedAt: minutesFromNow(-500),
    deferredAt: minutesFromNow(-400),
  }),
  buildTask(5, {
    priority: "low",
    openedMinutesAgo: 30,
    type: "manual",
    title: "Call the patient about the weight log",
    description: "Ask about the last three days of the weight log.",
    alertId: null,
    assigneeId: omarSubject,
    assignedAt: minutesFromNow(-20),
    dueInMinutes: 60 * 48,
  }),
];

/** `count` open, unassigned tasks of mixed priorities, for paging tests: task 1 is due first. */
export function manyTasks(count: number): TaskResponse[] {
  const order: TaskPriority[] = ["urgent", "high", "medium", "low"];
  return Array.from({ length: count }, (_, index) =>
    buildTask(index + 1, {
      priority: order[index % order.length] ?? "low",
      title: `Task ${String(index + 1)}`,
      dueInMinutes: 300 + index,
    }),
  );
}
