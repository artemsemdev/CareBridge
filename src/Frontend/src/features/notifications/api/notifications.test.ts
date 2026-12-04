import { describe, expect, it, vi } from "vitest";
import {
  invalidateNotifications,
  notificationKeys,
  notificationQueryOptions,
  unreadNotificationCountQueryOptions,
} from "@/features/notifications";
import { notificationsExamples } from "@/shared/api/generated/testing/notifications.handlers";
import { createTestQueryClient } from "@/test";

describe("the notifications' queries", () => {
  it("keys everything under one prefix, which the invalidation matches", async () => {
    const queryClient = createTestQueryClient();
    const invalidate = vi.spyOn(queryClient, "invalidateQueries");

    expect(notificationKeys.detail("n-1")).toEqual([
      "notifications",
      "notifications",
      "detail",
      "n-1",
    ]);
    expect(notificationKeys.unreadCount()).toEqual([
      "notifications",
      "notifications",
      "unread-count",
    ]);
    await invalidateNotifications(queryClient);

    expect(invalidate).toHaveBeenCalledWith({
      queryKey: ["notifications", "notifications"],
    });
  });

  it("reads one notification and the unread count through the BFF", async () => {
    // The default inbox is empty (testing/notification-handlers.ts); one notification is the OpenAPI example.
    const queryClient = createTestQueryClient();

    const notification = await queryClient.query(
      notificationQueryOptions(notificationsExamples.GetNotification.id),
    );
    const unread = await queryClient.query(
      unreadNotificationCountQueryOptions(),
    );

    expect(notification.subject).toBe(
      notificationsExamples.GetNotification.subject,
    );
    expect(unread).toEqual({ unreadCount: 0 });
  });
});
