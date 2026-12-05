import { CheckCheckIcon } from "lucide-react";
import type { MouseEvent } from "react";
import { NotificationList } from "@/features/notifications/center/NotificationList";
import type { NotificationListProps } from "@/features/notifications/center/NotificationList";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

export interface NotificationPanelProps extends Omit<
  NotificationListProps,
  "notifications" | "headingLevel"
> {
  /** The newest notifications, or `undefined` while they load or after they failed to load. */
  notifications: NotificationListProps["notifications"] | undefined;
  /** Why the notifications failed to load (the query's error), or `null`: shown instead of the list. */
  error?: unknown;
  /** Loads the notifications again after they failed ("Try again"). */
  onRetry?: () => void;
  unreadCount: number;
  markingAll?: boolean;
  onMarkAllRead: () => void;
  /** Opens the full inbox (`/inbox`): a plain left click, through the router. */
  onViewAll: () => void;
}

/**
 * The bell's panel: a heading with the unread count, "Mark all read", the newest notifications (`NotificationList`),
 * and a link to the full inbox. It is a labelled region inside the popover; the focus starts on its first control.
 * While the list loads it shows a skeleton; when it failed to load, the problem details with "Try again".
 */
export function NotificationPanel({
  notifications,
  unreadCount,
  error = null,
  onRetry,
  markingAll = false,
  onMarkAllRead,
  onViewAll,
  ...list
}: NotificationPanelProps) {
  return (
    <section
      aria-labelledby="notification-panel-title"
      className="flex flex-col"
    >
      <div className="flex items-center justify-between gap-2 border-b px-3 py-2">
        <div className="flex flex-col">
          <h2 id="notification-panel-title" className="text-sm font-semibold">
            Notifications
          </h2>
          <p className="text-xs text-muted-foreground">
            {unreadCount === 0 ? "All read" : `${String(unreadCount)} unread`}
          </p>
        </div>
        <Button
          type="button"
          size="sm"
          variant="ghost"
          disabled={unreadCount === 0 || markingAll}
          onClick={onMarkAllRead}
        >
          <CheckCheckIcon aria-hidden="true" />
          Mark all read
        </Button>
      </div>
      <div className="max-h-96 overflow-y-auto">
        {notifications === undefined && error !== null ? (
          <div className="p-3">
            <ProblemDetailsAlert
              problem={toProblemDetails(error)}
              action={
                <Button variant="outline" size="sm" onClick={onRetry}>
                  Try again
                </Button>
              }
            />
          </div>
        ) : notifications === undefined ? (
          <div className="p-3">
            <LoadingSkeleton
              variant="list"
              rows={3}
              label="Loading notifications…"
            />
          </div>
        ) : (
          <NotificationList notifications={notifications} {...list} />
        )}
      </div>
      <div className="border-t px-3 py-2">
        <a
          href="/inbox"
          className="text-sm font-medium text-primary underline-offset-4 hover:underline focus-visible:underline"
          onClick={(event: MouseEvent<HTMLAnchorElement>) => {
            if (event.button === 0 && !event.metaKey && !event.ctrlKey) {
              event.preventDefault();
              onViewAll();
            }
          }}
        >
          View all notifications
        </a>
      </div>
    </section>
  );
}
