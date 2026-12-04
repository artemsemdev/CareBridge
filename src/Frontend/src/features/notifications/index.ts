// The Notifications feature's public surface (src/features/README.md): the in-app notifications' query keys and
// reads, the invalidation the live updates hook (#81) uses, and the notification center's bell (#82), which the app
// shell shows in its header. The inbox page (`center/InboxPage`) is not exported: its route imports it from its own
// module, so it stays in the route's chunk.
export {
  invalidateNotifications,
  notificationKeys,
  notificationListQueryOptions,
  notificationQueryOptions,
  unreadNotificationCountQueryOptions,
} from "@/features/notifications/api/notifications";
export type { NotificationListParams } from "@/features/notifications/api/notifications";
export { NotificationBell } from "@/features/notifications/center/NotificationBell";
