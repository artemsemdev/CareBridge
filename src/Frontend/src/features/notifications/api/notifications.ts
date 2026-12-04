import {
  infiniteQueryOptions,
  mutationOptions,
  queryOptions,
} from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { createQueryKeys, unwrap } from "@/shared/api";
import { notificationsApi } from "@/shared/api/generated/notifications";
import { liveRefetchInterval } from "@/shared/live";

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

/**
 * How often the bell's counter and the open lists poll without a live connection; with one, each
 * `notificationReceived` push refreshes them (#81) and they poll every 5 minutes as a safety net.
 */
export const notificationRefreshInterval = 30_000;

/** Notifications per page: the bell's panel shows the first page, the inbox pages on with "Load more". */
export const notificationPageSize = 20;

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

/** How many of the user's notifications are unread (`GET /v1/notifications:countUnread`): the bell's badge. */
export function unreadNotificationCountQueryOptions() {
  return queryOptions({
    queryKey: notificationKeys.unreadCount(),
    queryFn: ({ signal }) =>
      unwrap(notificationsApi.GET("/v1/notifications:countUnread", { signal })),
    staleTime: 10_000,
    refetchInterval: liveRefetchInterval(notificationRefreshInterval),
    refetchOnWindowFocus: true,
  });
}

/** The user's notifications, newest first, one page per call with the API's cursor (`GET /v1/notifications`). */
export function notificationListQueryOptions(
  params: NotificationListParams = {},
) {
  return infiniteQueryOptions({
    queryKey: notificationKeys.list(params),
    queryFn: ({ pageParam, signal }) =>
      unwrap(
        notificationsApi.GET("/v1/notifications", {
          params: {
            query: {
              ...params,
              pageSize: notificationPageSize,
              ...(pageParam === undefined ? {} : { cursor: pageParam }),
            },
          },
          signal,
        }),
      ),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (lastPage) =>
      lastPage.hasMore && lastPage.nextCursor !== null
        ? lastPage.nextCursor
        : undefined,
    refetchInterval: liveRefetchInterval(notificationRefreshInterval),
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

/** Marks one notification read (`POST /v1/notifications/{id}:markRead`); idempotent. */
export function markNotificationReadMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...notificationKeys.all, "markRead"],
    mutationFn: (id: string) =>
      unwrap(
        notificationsApi.POST("/v1/notifications/{id}:markRead", {
          params: { path: { id } },
        }),
      ),
    onSettled: () => invalidateNotifications(queryClient),
  });
}

/** Marks every unread notification read (`POST /v1/notifications:markAllRead`); answers how many it marked. */
export function markAllNotificationsReadMutationOptions(
  queryClient: QueryClient,
) {
  return mutationOptions({
    mutationKey: [...notificationKeys.all, "markAllRead"],
    mutationFn: () =>
      unwrap(notificationsApi.POST("/v1/notifications:markAllRead")),
    onSettled: () => invalidateNotifications(queryClient),
  });
}
