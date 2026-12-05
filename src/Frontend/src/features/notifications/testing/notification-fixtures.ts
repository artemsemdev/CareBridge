// Test-only: synthetic in-app notifications (ADR-010) for the notification center's tests and stories, as the
// Notifications API returns them (`NotificationResponse`). The texts follow the API's templates: ids, codes, types and
// times only, never a reading or a name.
import type {
  NotificationResponse,
  Severity,
} from "@/shared/api/generated/notifications";

/** The fixtures' clock: 3 December 2026, 10:00 UTC. */
export const notificationFixtureNow = "2026-12-03T10:00:00.000Z";

/** Case 1 of the other features' fixtures. */
export const notificationCaseId = "019ae0d4-0000-7000-8000-000000000001";

/** A synthetic notification id: `019ae1d0-0000-7000-8000-000000000042`. */
export function notificationId(n: number): string {
  return `019ae1d0-0000-7000-8000-${String(n).padStart(12, "0")}`;
}

const severityWords: Record<NonNullable<Severity>, string> = {
  critical: "Critical",
  high: "High",
  medium: "Medium",
  low: "Low",
};

/**
 * A notification as the API returns it: an unread `alertRaised` of `severity`, created `minutesAgo` before the
 * fixtures' clock, linking to the case's alerts. Overrides replace any field.
 */
export function buildNotification(
  n: number,
  {
    severity = "high",
    minutesAgo = 5,
    ...overrides
  }: Partial<NotificationResponse> & { minutesAgo?: number } = {},
): NotificationResponse {
  const createdAt = new Date(
    Date.parse(notificationFixtureNow) - minutesAgo * 60_000,
  ).toISOString();
  const word = severity === null ? "" : severityWords[severity];
  return {
    id: notificationId(n),
    kind: "alertRaised",
    alertId: `019ae1a0-0000-7000-8000-${String(n).padStart(12, "0")}`,
    appointmentId: null,
    caseId: notificationCaseId,
    severity,
    alertType: "threshold",
    subject: `[CareBridge] ${word} alert on case ${notificationCaseId}`,
    body: `${word} threshold alert raised for case ${notificationCaseId}. Open the alerts of the case to triage it.`,
    link: `/alerts?caseId=${notificationCaseId}`,
    createdAt,
    readAt: null,
    isRead: false,
    ...overrides,
  };
}

/**
 * A missed appointment's notification as the API returns it (#269): an unread `appointmentMissed` of a follow-up visit
 * the patient did not come to, with no alert, severity or alert type, linking to the case's Appointments tab.
 */
export function buildMissedAppointmentNotification(
  n: number,
  overrides: Partial<NotificationResponse> & { minutesAgo?: number } = {},
): NotificationResponse {
  return buildNotification(n, {
    kind: "appointmentMissed",
    alertId: null,
    appointmentId: `019ae1b0-0000-7000-8000-${String(n).padStart(12, "0")}`,
    severity: null,
    alertType: null,
    subject: `[CareBridge] Missed follow-up visit on case ${notificationCaseId}`,
    body: `Follow-up visit scheduled for 2026-12-03 09:00 UTC missed for case ${notificationCaseId}: the patient did not come. Open the appointments of the case to follow up.`,
    link: `/cases/${notificationCaseId}?tab=appointments`,
    ...overrides,
  });
}

/** Newest first: a critical alert and an escalation unread, two older ones read. */
export const sampleNotifications: readonly NotificationResponse[] = [
  buildNotification(1, { severity: "critical", minutesAgo: 2 }),
  buildNotification(2, {
    kind: "alertEscalated",
    severity: "critical",
    minutesAgo: 20,
    subject: `[CareBridge] Escalated: critical alert on case ${notificationCaseId}`,
    body: `A critical alert on case ${notificationCaseId} was not acknowledged within its SLA.`,
  }),
  buildNotification(3, {
    severity: "medium",
    minutesAgo: 90,
    isRead: true,
    readAt: new Date(
      Date.parse(notificationFixtureNow) - 60 * 60_000,
    ).toISOString(),
  }),
  buildNotification(4, {
    severity: "low",
    minutesAgo: 60 * 26,
    alertType: "missedMilestone",
    isRead: true,
    readAt: new Date(
      Date.parse(notificationFixtureNow) - 60 * 60_000 * 25,
    ).toISOString(),
  }),
];
