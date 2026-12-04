// The Notifications feature's public surface (src/features/README.md): the in-app notifications' query keys and
// reads, and the invalidation the live updates hook (#81) uses. The notification center comes with #82.
export {
  invalidateNotifications,
  notificationKeys,
  notificationQueryOptions,
  unreadNotificationCountQueryOptions,
} from "@/features/notifications/api/notifications";
export type { NotificationListParams } from "@/features/notifications/api/notifications";
