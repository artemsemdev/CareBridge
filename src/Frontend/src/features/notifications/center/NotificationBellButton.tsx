import { BellIcon } from "lucide-react";
import type { ReactNode } from "react";
import { formatBadgeCount } from "@/features/notifications/center/format";
import { Button } from "@/shared/ui/button";
import { Popover, PopoverContent, PopoverTrigger } from "@/shared/ui/popover";

export interface NotificationBellButtonProps {
  unreadCount: number;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** The panel shown while the popover is open (`NotificationPanel`). */
  children: ReactNode;
}

/**
 * The header's bell: a button named "Notifications, 3 unread" with a visual badge, which opens the panel in a popover
 * (Escape or a click outside closes it, and the focus returns to the bell). The name holds the badge's text ("99+" past
 * 99), so the name matches what is on screen (WCAG 2.5.3). The count is in the button's name only, not
 * a live region: it changes with every push, and the new notification's toast already says what arrived.
 */
export function NotificationBellButton({
  unreadCount,
  open,
  onOpenChange,
  children,
}: NotificationBellButtonProps) {
  return (
    <Popover open={open} onOpenChange={onOpenChange}>
      <PopoverTrigger asChild>
        <Button
          variant="ghost"
          size="icon-sm"
          className="relative"
          aria-label={
            unreadCount === 0
              ? "Notifications"
              : `Notifications, ${formatBadgeCount(unreadCount)} unread`
          }
        >
          <BellIcon aria-hidden="true" />
          {unreadCount > 0 && (
            <span
              aria-hidden="true"
              data-unread-badge=""
              className="absolute -top-1 -right-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-status-critical px-1 text-[0.625rem] leading-none font-semibold text-status-critical-foreground"
            >
              {formatBadgeCount(unreadCount)}
            </span>
          )}
        </Button>
      </PopoverTrigger>
      <PopoverContent
        align="end"
        aria-label="Notifications"
        className="w-96 max-w-[calc(100vw-2rem)] gap-0 p-0"
      >
        {children}
      </PopoverContent>
    </Popover>
  );
}
