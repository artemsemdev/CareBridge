import { useInfiniteQuery, useQuery } from "@tanstack/react-query";
import { useRouter } from "@tanstack/react-router";
import { useState } from "react";
import {
  notificationListQueryOptions,
  unreadNotificationCountQueryOptions,
} from "@/features/notifications/api/notifications";
import { NotificationBellButton } from "@/features/notifications/center/NotificationBellButton";
import { NotificationPanel } from "@/features/notifications/center/NotificationPanel";
import { useNotificationCenter } from "@/features/notifications/center/use-notification-center";
import { useMinuteClock } from "@/shared/hooks/use-minute-clock";

/** How many notifications the panel shows: the newest; the inbox has the rest. */
export const panelLimit = 10;

/**
 * The notification center in the header (#82), for `notifications.inbox` (every persona): the bell with the unread
 * count (`GET /v1/notifications:countUnread`), and its panel with the newest notifications, mark read and mark all
 * read. The count refreshes on each `notificationReceived` push (#81), every 30 seconds without the live connection,
 * and when the window regains focus; the list loads when the panel opens. Following a notification marks it read and
 * opens its link with the router, and closes the panel.
 */
export function NotificationBell() {
  const [open, setOpen] = useState(false);
  const router = useRouter();
  const count = useQuery(unreadNotificationCountQueryOptions());
  const list = useInfiniteQuery({
    ...notificationListQueryOptions(),
    enabled: open,
  });
  const center = useNotificationCenter();
  const now = useMinuteClock();
  const unreadCount = Number(count.data?.unreadCount ?? 0);
  const notifications = list.data?.pages
    .flatMap((page) => page.items)
    .slice(0, panelLimit);

  return (
    <NotificationBellButton
      unreadCount={unreadCount}
      open={open}
      onOpenChange={setOpen}
    >
      <NotificationPanel
        notifications={notifications}
        error={list.error}
        onRetry={() => {
          void list.refetch();
        }}
        unreadCount={unreadCount}
        now={now}
        pending={center.pending}
        markingAll={center.markingAll}
        onMarkAllRead={() => {
          void center.markAllRead();
        }}
        onMarkRead={center.markRead}
        onOpen={(notification) => {
          setOpen(false);
          center.open(notification);
        }}
        onViewAll={() => {
          setOpen(false);
          void router.navigate({ to: "/inbox" });
        }}
      />
    </NotificationBellButton>
  );
}
