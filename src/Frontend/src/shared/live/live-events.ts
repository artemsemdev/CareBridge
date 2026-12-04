import * as z from "zod/mini";

/**
 * The BFF's live hub (#81, src/Bff/CareBridge.Bff/README.md): same origin, authenticated by the session cookie. The
 * hub is server-to-client only; the SPA never invokes a hub method.
 */
export const liveHubPath = "/bff/hubs/live";

/** The methods the hub calls on the client. The SignalR JavaScript client matches them case-insensitively. */
export const liveMethods = {
  alertChanged: "alertChanged",
  notificationReceived: "notificationReceived",
  taskChanged: "taskChanged",
} as const;

// The payloads carry ids, a change, a severity or priority and nothing else (no PHI, event contract policy §5): the
// SPA re-reads what changed through the context APIs. They are not in an OpenAPI document, so they are checked here at
// run time, and a payload that does not match is ignored rather than trusted.

const alertChangedSchema = z.object({
  change: z.enum(["raised", "acknowledged", "resolved", "escalated"]),
  alertId: z.string().check(z.minLength(1)),
  caseId: z.string().check(z.minLength(1)),
  severity: z.enum(["low", "medium", "high", "critical"]),
  observationId: z.optional(z.string()),
});

const notificationReceivedSchema = z.object({
  notificationId: z.string().check(z.minLength(1)),
  alertId: z.optional(z.string()),
  caseId: z.optional(z.string()),
});

const taskChangedSchema = z.object({
  change: z.enum(["created", "assigned", "statusChanged"]),
  taskId: z.string().check(z.minLength(1)),
  caseId: z.string().check(z.minLength(1)),
  priority: z.optional(z.enum(["low", "medium", "high", "urgent"])),
  status: z.optional(
    z.enum(["open", "inProgress", "completed", "deferred", "canceled"]),
  ),
  assignedToYou: z.optional(z.boolean()),
});

/** An alert was raised, acknowledged, resolved or escalated: sent to every role that holds `alerts.read`. */
export type AlertChangedEvent = z.infer<typeof alertChangedSchema>;

/** An in-app notification was sent to the signed-in user (and to nobody else's connection). */
export type NotificationReceivedEvent = z.infer<
  typeof notificationReceivedSchema
>;

/**
 * A care task was created, assigned or changed status: sent to every role that holds `coordination.read`; an
 * assignment is also sent to the assignee, with `assignedToYou: true`.
 */
export type TaskChangedEvent = z.infer<typeof taskChangedSchema>;

function parseWith<T>(
  schema: z.ZodMiniType<T>,
  payload: unknown,
): T | undefined {
  const result = schema.safeParse(payload);
  return result.success ? result.data : undefined;
}

/** The payload of `alertChanged`, or `undefined` when it does not match the contract. */
export function parseAlertChanged(
  payload: unknown,
): AlertChangedEvent | undefined {
  return parseWith(alertChangedSchema, payload);
}

/** The payload of `notificationReceived`, or `undefined` when it does not match the contract. */
export function parseNotificationReceived(
  payload: unknown,
): NotificationReceivedEvent | undefined {
  return parseWith(notificationReceivedSchema, payload);
}

/** The payload of `taskChanged`, or `undefined` when it does not match the contract. */
export function parseTaskChanged(
  payload: unknown,
): TaskChangedEvent | undefined {
  return parseWith(taskChangedSchema, payload);
}
