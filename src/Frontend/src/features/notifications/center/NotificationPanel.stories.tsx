import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { NotificationPanel } from "@/features/notifications/center/NotificationPanel";
import {
  buildMissedAppointmentNotification,
  notificationFixtureNow,
  notificationId,
  sampleNotifications,
} from "@/features/notifications/testing/notification-fixtures";
import { unavailableError } from "../../../../.storybook/request-states";

/**
 * The bell's panel as the popover shows it (`NotificationBellButton` renders it in a portal, which a screenshot of the
 * story root would miss): framed here like the popover.
 */
const meta = {
  title: "Notifications/Notification center/Panel",
  component: NotificationPanel,
  decorators: [
    (Story) => (
      <div className="w-96 max-w-full rounded-md border bg-popover text-popover-foreground shadow-md">
        <Story />
      </div>
    ),
  ],
  args: {
    notifications: sampleNotifications,
    unreadCount: 2,
    now: Date.parse(notificationFixtureNow),
    onOpen: fn(),
    onMarkRead: fn(),
    onMarkAllRead: fn(),
    onViewAll: fn(),
  },
} satisfies Meta<typeof NotificationPanel>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * Newest first: the unread ones with a bar and a bold subject (and "Unread" for a screen reader, so never colour
 * alone) and a "Mark read" button each; the read ones plain. Each subject links to the alerts of its case.
 */
export const Mixed: Story = {
  tags: ["visual"],
  // Assertions only: the visual baseline is taken after the play function, so it must leave no focus or hover behind.
  play: async ({ canvas, canvasElement }) => {
    await expect(canvas.getByText("2 unread")).toBeVisible();
    const unread = canvasElement.querySelectorAll("li[data-unread]");
    await expect(unread).toHaveLength(2);
    await expect(unread[0]).toHaveAttribute(
      "data-notification-id",
      notificationId(1),
    );
  },
};

/** "Mark read" on one notification, and "Mark all read", hand the work to the page. */
export const MarksRead: Story = {
  play: async ({ canvas, args, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("button", {
        name: `Mark read: ${sampleNotifications[0]?.subject ?? ""}`,
      }),
    );
    await expect(args.onMarkRead).toHaveBeenCalledWith(sampleNotifications[0]);
    await userEvent.click(
      canvas.getByRole("button", { name: "Mark all read" }),
    );
    await expect(args.onMarkAllRead).toHaveBeenCalledOnce();
  },
};

/** Following a notification (a plain click) hands it to the page, which marks it read and navigates. */
export const OpensTarget: Story = {
  play: async ({ canvas, args, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("link", { name: sampleNotifications[1]?.subject }),
    );
    await expect(args.onOpen).toHaveBeenCalledWith(sampleNotifications[1]);
    await userEvent.click(
      canvas.getByRole("link", { name: "View all notifications" }),
    );
    await expect(args.onViewAll).toHaveBeenCalledOnce();
  },
};

/** A missed appointment (#269): its kind and no severity badge; the subject links to the case's Appointments tab. */
export const MissedAppointment: Story = {
  args: {
    notifications: [
      buildMissedAppointmentNotification(9, { minutesAgo: 1 }),
      ...sampleNotifications,
    ],
    unreadCount: 3,
  },
  play: async ({ canvas, canvasElement }) => {
    const [missed] = canvasElement.querySelectorAll("li[data-notification-id]");
    await expect(missed).toHaveTextContent(/^Appointment missed/);
    await expect(missed?.querySelector("[data-slot=status-badge]")).toBeNull();
    await expect(
      canvas.getByRole("link", { name: /Missed follow-up visit/ }),
    ).toHaveAttribute("href", expect.stringMatching(/\?tab=appointments$/));
  },
};

/** Everything read: "Mark all read" is disabled. */
export const AllRead: Story = {
  args: {
    notifications: sampleNotifications.map((notification) => ({
      ...notification,
      isRead: true,
    })),
    unreadCount: 0,
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByText("All read")).toBeVisible();
    await expect(
      canvas.getByRole("button", { name: "Mark all read" }),
    ).toBeDisabled();
  },
};

/** Nothing yet. */
export const Empty: Story = {
  args: { notifications: [], unreadCount: 0 },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "No notifications" }),
    ).toBeVisible();
  },
};

/**
 * The list failed to load: the request's problem details (`role="alert"`) with "Try again" in the list's place, rather
 * than a skeleton that never ends. The heading, the unread count and the link to the inbox stay.
 */
export const Error: Story = {
  tags: ["visual"],
  args: { notifications: undefined, error: unavailableError, onRetry: fn() },
  // Assertions only: the visual baseline is taken after the play function, so it must leave no focus or hover behind.
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(canvas.queryByRole("list")).not.toBeInTheDocument();
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
    await expect(
      canvas.getByRole("link", { name: "View all notifications" }),
    ).toBeVisible();
  },
};

/** "Try again" asks the page to load the list again. */
export const RetriesAfterError: Story = {
  args: { notifications: undefined, error: unavailableError, onRetry: fn() },
  play: async ({ args, canvas, userEvent }) => {
    await userEvent.click(canvas.getByRole("button", { name: "Try again" }));
    await expect(args.onRetry).toHaveBeenCalledOnce();
  },
};

/** While the list loads. */
export const Loading: Story = {
  args: { notifications: undefined },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText("Loading notifications…"),
    ).toBeInTheDocument();
  },
};
