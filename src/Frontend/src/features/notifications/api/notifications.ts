import { queryOptions } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { createQueryKeys, unwrap } from "@/shared/api";
import { notificationsApi } from "@/shared/api/generated/notifications";

/** The query of the inbox as the API takes it (`GET /v1/notifications?unread=`), and as its query key holds it. */
export interface NotificationListParams {
  unread?: boolean;
}

/**
 * The query keys of the signed-in user's in-app notifications: `["notifications", "notifications", ...]`. The inbox's
 * pages are `list(params)` (#82), one notification `detail(id)`, the bell's counter `unreadCount()`. Every change
 * (a new notification, marking one read) invalidates `all`.
 */
export const notificationKeys = {
  ...createQueryKeys<NotificationListParams>("notifications", "notifications"),
  unreadCount: () =>
    ["notifications", "notifications", "unread-count"] as const,
};

/** One of the user's notifications (`GET /v1/notifications/{id}`); another user's is a `404`. */
export function notificationQueryOptions(id: string) {
  return queryOptions({
    queryKey: notificationKeys.detail(id),
    queryFn: ({ signal }) =>
      unwrap(
        notificationsApi.GET("/v1/notifications/{id}", {
          params: { path: { id } },
          signal,
        }),
      ),
  });
}

/** How many of the user's notifications are unread (`GET /v1/notifications:countUnread`). */
export function unreadNotificationCountQueryOptions() {
  return queryOptions({
    queryKey: notificationKeys.unreadCount(),
    queryFn: ({ signal }) =>
      unwrap(notificationsApi.GET("/v1/notifications:countUnread", { signal })),
  });
}

/**
 * Marks every notification query stale and refetches the ones on screen: the inbox, the counter and any notification
 * shown. For other features and the live updates hook (#81), which must not reach into `notificationKeys`.
 */
export function invalidateNotifications(
  queryClient: QueryClient,
): Promise<void> {
  return queryClient.invalidateQueries({ queryKey: notificationKeys.all });
}
