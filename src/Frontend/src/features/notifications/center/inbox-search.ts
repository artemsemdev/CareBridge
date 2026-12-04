import * as z from "zod/mini";
import type { NotificationListParams } from "@/features/notifications/api/notifications";

/**
 * The search params of `/inbox` (#82): `unread=true` shows the unread notifications only; without it, all of them.
 * Any other value falls back to all, and the router writes the corrected address back.
 */
export const inboxSearchSchema = z.object({
  unread: z.catch(z.optional(z.literal(true)), undefined),
});

/** The validated search params of `/inbox`, as `useSearch` returns them. */
export type InboxSearch = z.output<typeof inboxSearchSchema>;

/** The API's query for the address's search params. */
export function toNotificationListParams(
  search: InboxSearch,
): NotificationListParams {
  return search.unread === true ? { unread: true } : {};
}
