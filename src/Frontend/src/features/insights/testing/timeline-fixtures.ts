// Test-only: synthetic case timelines for the Timeline tab's tests and stories (#88). The summaries are written like the
// insights projector's (codes, statuses and dates, never clinical values or personal data); every id is synthetic.
import type {
  TimelineCategory,
  TimelineEntry,
} from "@/shared/api/generated/insights";

/** The instant the timeline fixtures are written against: "today" is 4 December 2026 (UTC). */
export const timelineFixtureNow = "2026-12-04T09:30:00.000Z";

/** The case the fixtures' entries belong to (the care-management fixtures' first case). */
export const timelineCaseId = "019ae0d4-0000-7000-8000-000000000001";

function syntheticId(prefix: string, n: number): string {
  return `019ae0d4-${prefix}-7000-8000-${String(n).padStart(12, "0")}`;
}

const noRelatedIds = {
  carePlanId: null,
  milestoneId: null,
  observationId: null,
  alertId: null,
  taskId: null,
  appointmentId: null,
  notificationId: null,
} as const;

/** One timeline entry of the fixtures' case; `n` picks its event id. */
export function timelineEntry(
  n: number,
  category: TimelineCategory,
  eventType: string,
  occurredAt: string,
  summary: string,
  extra: Partial<TimelineEntry> = {},
): TimelineEntry {
  return {
    eventId: syntheticId("7e00", n),
    caseId: timelineCaseId,
    category,
    eventType,
    occurredAt,
    summary,
    severity: null,
    ...noRelatedIds,
    ...extra,
  };
}

/**
 * A case's week, newest first as the API sends it: an abnormal reading this morning raised a critical alert, which
 * created a task and sent a notification; yesterday an appointment was booked and the alert of the day before was
 * resolved; the case opened, and its plan was activated, on 1 December.
 */
export const sampleTimeline: TimelineEntry[] = [
  timelineEntry(
    9,
    "task",
    "task-created",
    "2026-12-04T08:01:06.004512+00:00",
    "Task alert-follow-up created, Urgent priority, due 2026-12-04 09:01 UTC",
    { taskId: syntheticId("7a5c", 1), alertId: syntheticId("71e7", 2) },
  ),
  timelineEntry(
    8,
    "notification",
    "notification-sent",
    "2026-12-04T08:01:05.900000+00:00",
    "In-app notification sent (alert-raised)",
    { notificationId: syntheticId("70f1", 1) },
  ),
  timelineEntry(
    7,
    "alert",
    "alert-raised",
    "2026-12-04T08:01:05.120318+00:00",
    "Critical threshold alert raised (rule threshold.systolic-blood-pressure)",
    {
      severity: "critical",
      alertId: syntheticId("71e7", 2),
      observationId: syntheticId("0b5e", 2),
    },
  ),
  timelineEntry(
    6,
    "observation",
    "observation-recorded",
    "2026-12-04T08:01:04.500000+00:00",
    "Observation 8480-6 recorded",
    { observationId: syntheticId("0b5e", 2) },
  ),
  timelineEntry(
    5,
    "appointment",
    "appointment-booked",
    "2026-12-03T15:20:00.000000+00:00",
    "FollowUpVisit appointment booked for 2026-12-08 10:00 UTC",
    { appointmentId: syntheticId("0a99", 1) },
  ),
  timelineEntry(
    4,
    "alert",
    "alert-resolved",
    "2026-12-03T11:45:00.000000+00:00",
    "High alert resolved",
    { severity: "high", alertId: syntheticId("71e7", 1) },
  ),
  timelineEntry(
    3,
    "carePlan",
    "milestone-completed",
    "2026-12-02T09:10:00.000000+00:00",
    "Milestone follow-up-call-48h completed (manually)",
    { carePlanId: syntheticId("0c9a", 1), milestoneId: syntheticId("0e51", 1) },
  ),
  timelineEntry(
    2,
    "carePlan",
    "care-plan-activated",
    "2026-12-01T10:00:01.000000+00:00",
    "Care plan heart-failure v1 activated with 6 milestones",
    { carePlanId: syntheticId("0c9a", 1) },
  ),
  timelineEntry(
    1,
    "case",
    "case-opened",
    "2026-12-01T10:00:00.000000+00:00",
    "Case opened, discharged on 2026-11-30",
  ),
];

/**
 * `count` entries, one an hour going back from the fixtures' instant, cycling through the categories: enough for
 * several pages, spread over a few days.
 */
export function buildTimeline(count: number): TimelineEntry[] {
  const categories: TimelineCategory[] = ["alert", "task", "observation"];
  return Array.from({ length: count }, (_, index) => {
    const category = categories[index % categories.length] ?? "task";
    const occurredAt = new Date(
      Date.parse(timelineFixtureNow) - (index + 1) * 60 * 60 * 1000,
    ).toISOString();
    return timelineEntry(
      1000 + count - index,
      category,
      `${category}-event`,
      occurredAt,
      `Synthetic ${category} event ${String(count - index)}`,
      category === "alert" ? { severity: "medium" } : {},
    );
  });
}
