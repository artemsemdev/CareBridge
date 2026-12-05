import type { Meta, StoryObj } from "@storybook/react-vite";
import { useState } from "react";
import { expect, fn, screen, waitFor, within } from "storybook/test";
import { settleAnimations } from "@/features/care-management/testing/animations";
import { NotificationBellButton } from "@/features/notifications/center/NotificationBellButton";
import { NotificationPanel } from "@/features/notifications/center/NotificationPanel";
import {
  notificationFixtureNow,
  sampleNotifications,
} from "@/features/notifications/testing/notification-fixtures";

function Bell({ unreadCount }: { unreadCount: number }) {
  const [open, setOpen] = useState(false);
  return (
    <div className="flex justify-end p-2">
      <NotificationBellButton
        unreadCount={unreadCount}
        open={open}
        onOpenChange={setOpen}
      >
        <NotificationPanel
          notifications={sampleNotifications}
          unreadCount={unreadCount}
          now={Date.parse(notificationFixtureNow)}
          onOpen={fn()}
          onMarkRead={fn()}
          onMarkAllRead={fn()}
          onViewAll={fn()}
        />
      </NotificationBellButton>
    </div>
  );
}

const meta = {
  title: "Notifications/Notification center/Bell",
  component: Bell,
  args: { unreadCount: 2 },
} satisfies Meta<typeof Bell>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * The header's bell: its name says how many are unread ("Notifications, 2 unread"), the badge shows it; it opens the
 * panel in a popover, and Escape closes it and returns the focus to the bell.
 */
export const Unread: Story = {
  play: async ({ canvas, userEvent }) => {
    const bell = canvas.getByRole("button", {
      name: "Notifications, 2 unread",
    });
    await userEvent.click(bell);
    const panel = await screen.findByRole("region", { name: "Notifications" });
    await settleAnimations();
    await expect(within(panel).getByText("2 unread")).toBeVisible();
    await userEvent.keyboard("{Escape}");
    await settleAnimations();
    // The panel unmounts after its exit transition, which can outlast one animation frame on a busy runner.
    await waitFor(() =>
      expect(
        screen.queryByRole("region", { name: "Notifications" }),
      ).not.toBeInTheDocument(),
    );
    await waitFor(() => expect(bell).toHaveFocus());
  },
};

/** No unread notification: the name is just "Notifications", without a badge. */
export const NothingUnread: Story = {
  args: { unreadCount: 0 },
  play: async ({ canvas, canvasElement }) => {
    await expect(
      canvas.getByRole("button", { name: "Notifications" }),
    ).toBeVisible();
    await expect(canvasElement.querySelector("[data-unread-badge]")).toBeNull();
  },
};

/** Past 99 the badge says "99+", and so does the name. */
export const Many: Story = {
  args: { unreadCount: 120 },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("button", { name: "Notifications, 99+ unread" }),
    ).toHaveTextContent("99+");
  },
};
