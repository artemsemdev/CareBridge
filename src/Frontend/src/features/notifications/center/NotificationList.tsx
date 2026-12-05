import { cn } from "cn";
import { BellOffIcon, CheckIcon } from "lucide-react";
import type { MouseEvent } from "react";
import {
  formatAgo,
  formatUtcTime,
} from "@/features/notifications/center/format";
import type {
  NotificationKind,
  NotificationResponse,
  Severity,
} from "@/shared/api/generated/notifications";
import { isLocalUrl } from "@/shared/auth/session";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";
import { StatusBadge } from "@/shared/ui/status-badge";
import type { StatusTone } from "@/shared/ui/status-badge";

/** An alert's severity; a notification that is not about an alert (a missed appointment) has none. */
type AlertSeverity = NonNullable<Severity>;

const severityTones: Record<AlertSeverity, StatusTone> = {
  critical: "critical",
  high: "high",
  medium: "medium",
  low: "info",
};

const severityLabels: Record<AlertSeverity, string> = {
  critical: "Critical",
  high: "High",
  medium: "Medium",
  low: "Low",
};

const kindLabels: Record<NotificationKind, string> = {
  alertRaised: "Alert raised",
  alertEscalated: "Alert escalated",
  appointmentMissed: "Appointment missed",
};

export interface NotificationListProps {
  /** The notifications, newest first (the API's order). */
  notifications: readonly NotificationResponse[];
  /** The time the "5 min ago" texts are counted from. */
  now: number;
  /** Follows a notification's link (a plain left click): the page marks it read and navigates with the router. */
  onOpen: (notification: NotificationResponse) => void;
  onMarkRead: (notification: NotificationResponse) => void;
  /** The notifications being marked read: their buttons are disabled. */
  pending?: ReadonlySet<string>;
  /** The heading level of the empty state's title. */
  headingLevel?: 2 | 3;
}

/**
 * A list of notifications, newest first. An unread one is highlighted (a tinted surface and a bold subject) and says
 * "Unread" to a screen reader, so it never depends on colour; it has a "Mark read" button. An alert's notification
 * shows its severity; a missed appointment's has none, only its kind. The subject links to the notification's target
 * (an alert queue, a case's tab or a task, a local address only); following it marks it read.
 */
export function NotificationList({
  notifications,
  now,
  onOpen,
  onMarkRead,
  pending,
  headingLevel = 3,
}: NotificationListProps) {
  if (notifications.length === 0) {
    return (
      <EmptyState
        icon={BellOffIcon}
        headingLevel={headingLevel}
        title="No notifications"
        description="Alerts, escalations and missed appointments sent to you appear here."
      />
    );
  }
  return (
    <ul className="flex flex-col divide-y">
      {notifications.map((notification) => (
        <li
          key={notification.id}
          data-notification-id={notification.id}
          data-unread={notification.isRead ? undefined : ""}
          className={cn(
            "flex items-start gap-3 border-l-4 px-3 py-2.5",
            notification.isRead ? "border-l-transparent" : "border-l-primary",
          )}
        >
          <div className="flex min-w-0 flex-1 flex-col gap-1">
            <div className="flex flex-wrap items-center gap-2">
              {notification.severity !== null && (
                <StatusBadge tone={severityTones[notification.severity]}>
                  {severityLabels[notification.severity]}
                </StatusBadge>
              )}
              <span className="text-xs text-muted-foreground">
                {kindLabels[notification.kind]}
              </span>
              <time
                dateTime={notification.createdAt}
                title={formatUtcTime(notification.createdAt)}
                className="text-xs text-muted-foreground"
              >
                {formatAgo(notification.createdAt, now)}
              </time>
            </div>
            <p
              className={cn(
                "text-sm break-words",
                notification.isRead ? "font-normal" : "font-semibold",
              )}
            >
              {!notification.isRead && (
                <span className="sr-only">Unread: </span>
              )}
              {isLocalUrl(notification.link) ? (
                <a
                  href={notification.link}
                  className="underline-offset-4 hover:underline focus-visible:underline"
                  onClick={(event: MouseEvent<HTMLAnchorElement>) => {
                    if (
                      event.button !== 0 ||
                      event.metaKey ||
                      event.ctrlKey ||
                      event.shiftKey ||
                      event.altKey
                    ) {
                      return;
                    }
                    event.preventDefault();
                    onOpen(notification);
                  }}
                >
                  {notification.subject}
                </a>
              ) : (
                notification.subject
              )}
            </p>
            <p className="text-xs break-words text-muted-foreground">
              {notification.body}
            </p>
          </div>
          {!notification.isRead && (
            <Button
              type="button"
              size="icon-sm"
              variant="ghost"
              disabled={pending?.has(notification.id) ?? false}
              aria-label={`Mark read: ${notification.subject}`}
              title="Mark read"
              onClick={() => {
                onMarkRead(notification);
              }}
            >
              <CheckIcon aria-hidden="true" />
            </Button>
          )}
        </li>
      ))}
    </ul>
  );
}
