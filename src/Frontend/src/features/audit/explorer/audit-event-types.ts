/**
 * The event types the audit log records (audit-log.md §1), by the context that publishes them: the CloudEvents type
 * names of `contracts/events` (`carebridge.<context>.<event>`). The explorer's event type filter offers them; the API
 * filters by the full name. `audit-event-types.test.ts` fails when an event is added to or removed from
 * `contracts/events`, so the filter cannot drift from what is recorded.
 */
export const auditEventTypesBySource = {
  "care-management": [
    "case-opened",
    "case-status-changed",
    "care-plan-activated",
    "milestone-completed",
    "milestone-skipped",
    "milestone-missed",
  ],
  monitoring: [
    "observation-recorded",
    "alert-raised",
    "alert-acknowledged",
    "alert-resolved",
    "alert-escalated",
  ],
  coordination: [
    "task-created",
    "task-assigned",
    "task-status-changed",
    "task-completed",
    "appointment-booked",
    "appointment-status-changed",
    "appointment-completed",
    "appointment-missed",
  ],
  notifications: ["notification-sent"],
  audit: ["patient-record-accessed"],
} as const satisfies Record<string, readonly string[]>;

export type AuditSource = keyof typeof auditEventTypesBySource;

/** How the filter names each source context. */
export const auditSourceLabels: Record<AuditSource, string> = {
  "care-management": "Care management",
  monitoring: "Monitoring",
  coordination: "Coordination",
  notifications: "Notifications",
  audit: "Access (case reads)",
};

/** The full event type name: `carebridge.monitoring.alert-raised`. */
export function eventTypeName(source: string, event: string): string {
  return `carebridge.${source}.${event}`;
}

/** Every recorded event type, by its full name. */
export const auditEventTypes: readonly string[] = Object.entries(
  auditEventTypesBySource,
).flatMap(([source, events]) =>
  events.map((event) => eventTypeName(source, event)),
);

/** The event part of a full type name, for display: `carebridge.monitoring.alert-raised` → `alert-raised`. */
export function shortEventType(eventType: string): string {
  return eventType.split(".").at(-1) ?? eventType;
}
