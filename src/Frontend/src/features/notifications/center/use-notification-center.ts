import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useRouter } from "@tanstack/react-router";
import { useState } from "react";
import { toast } from "sonner";
import {
  markAllNotificationsReadMutationOptions,
  markNotificationReadMutationOptions,
} from "@/features/notifications/api/notifications";
import { toErrorNotice } from "@/shared/api";
import type { NotificationResponse } from "@/shared/api/generated/notifications";

function showError(error: unknown) {
  const notice = toErrorNotice(error);
  toast.error(notice.title, { description: notice.description });
}

/**
 * The notification center's changes: mark one read, mark all read, and open one (mark it read, then follow its local
 * link with the router). Each refreshes the counter and the lists (`api/notifications.ts`); a failure is a toast.
 */
export function useNotificationCenter() {
  const queryClient = useQueryClient();
  const router = useRouter();
  const markRead = useMutation(
    markNotificationReadMutationOptions(queryClient),
  );
  const markAll = useMutation(
    markAllNotificationsReadMutationOptions(queryClient),
  );
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());

  async function markOne(notification: NotificationResponse) {
    setPending((previous) => new Set(previous).add(notification.id));
    try {
      await markRead.mutateAsync(notification.id);
    } catch (error) {
      showError(error);
    } finally {
      setPending((previous) => {
        const next = new Set(previous);
        next.delete(notification.id);
        return next;
      });
    }
  }

  return {
    pending,
    markingAll: markAll.isPending,
    markRead: (notification: NotificationResponse) => {
      void markOne(notification);
    },
    markAllRead: async () => {
      try {
        const { markedCount } = await markAll.mutateAsync();
        const count = Number(markedCount);
        toast.success(
          count === 0
            ? "No unread notifications"
            : `Marked ${String(count)} ${count === 1 ? "notification" : "notifications"} read`,
        );
      } catch (error) {
        showError(error);
      }
    },
    /** Marks the notification read (if it is not) and opens its link; the history parses its query string. */
    open: (notification: NotificationResponse) => {
      if (!notification.isRead) {
        void markOne(notification);
      }
      router.history.push(notification.link);
    },
  };
}
