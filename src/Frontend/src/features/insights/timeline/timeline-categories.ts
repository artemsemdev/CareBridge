import type { TimelineCategory } from "@/shared/api/generated/insights";

/**
 * Every category of a timeline entry, in the order the filter shows them: the case's own events first, then the
 * contexts in the order a case moves through them. They are the API's `TimelineCategory` values
 * (`contracts/openapi/insights.v1.json`); `timeline-categories.test.ts` fails when the API adds or removes one.
 */
export const timelineCategories = [
  "case",
  "carePlan",
  "observation",
  "alert",
  "task",
  "appointment",
  "notification",
] as const satisfies readonly TimelineCategory[];

/** A category as the filter names it, in the plural ("Alerts"). */
export const timelineCategoryLabels: Record<TimelineCategory, string> = {
  case: "Case",
  carePlan: "Care plan",
  observation: "Observations",
  alert: "Alerts",
  task: "Tasks",
  appointment: "Appointments",
  notification: "Notifications",
};

/** A category as one entry names it, in the singular ("Alert"). */
export const timelineCategoryNames: Record<TimelineCategory, string> = {
  case: "Case",
  carePlan: "Care plan",
  observation: "Observation",
  alert: "Alert",
  task: "Task",
  appointment: "Appointment",
  notification: "Notification",
};

/**
 * The categories of a `category` param (`alert,task`): the known ones, each once, in the filter's order. An empty list
 * means every category.
 */
export function parseTimelineCategories(
  value: string | undefined,
): TimelineCategory[] {
  const requested = new Set((value ?? "").split(","));
  return timelineCategories.filter((category) => requested.has(category));
}

/** The `category` param for a list of categories, or `undefined` (left out of the address) for none: every category. */
export function formatTimelineCategories(
  categories: readonly TimelineCategory[],
): string | undefined {
  const value = timelineCategories
    .filter((category) => categories.includes(category))
    .join(",");
  return value === "" ? undefined : value;
}
