import { act, screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  buildMissedAppointmentNotification,
  buildNotification,
  notificationCaseId,
  notificationFixtureNow,
  notificationId,
  sampleNotifications,
} from "@/features/notifications/testing/notification-fixtures";
import { NotificationApiFake } from "@/features/notifications/testing/notification-handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { createdLiveConnections } from "@/shared/live/testing/fake-live-connection";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The notification center (#82) through the app's router, against a fake of the inbox (testing/notification-handlers.ts):
// the header's bell and its count, the panel (newest first, unread highlighted, mark read, mark all read, links), the
// inbox page, the Inbox counter, every persona, and the live refresh.

function serve(fake = new NotificationApiFake(sampleNotifications)) {
  server.use(...fake.handlers());
  return fake;
}

async function renderShell(path = "/", user: CurrentUser = demoPersonas.cora) {
  const result = renderRoute(path, { user });
  await screen.findByRole("navigation", { name: "Main" }, { timeout: 5_000 });
  return result;
}

function bell() {
  return within(screen.getByRole("banner")).getByRole("button", {
    name: /^Notifications/,
  });
}

async function openPanel(user: { click: (element: Element) => Promise<void> }) {
  await waitFor(() => {
    expect(bell()).toHaveAccessibleName(/unread$/);
  });
  await user.click(bell());
  return screen.findByRole("region", { name: "Notifications" });
}

function entries(container: HTMLElement): HTMLElement[] {
  return [
    ...container.querySelectorAll<HTMLElement>("li[data-notification-id]"),
  ];
}

describe("the notification bell", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(notificationFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("shows the unread count in the header, without a live region", async () => {
    serve();
    await renderShell();

    await waitFor(() => {
      expect(bell()).toHaveAccessibleName("Notifications, 2 unread");
    });
    expect(bell().querySelector("[data-unread-badge]")).toHaveTextContent("2");
    expect(bell().closest("[aria-live]")).toBeNull();
  });

  it("says nothing more than its name with no unread notification", async () => {
    await renderShell();

    await waitFor(() => {
      expect(bell()).toHaveAccessibleName("Notifications");
    });
    expect(bell().querySelector("[data-unread-badge]")).toBeNull();
  });

  it("lists the newest notifications first, the unread ones highlighted", async () => {
    const fake = serve();
    const { user } = await renderShell();

    const panel = await openPanel(user);

    await waitFor(() => {
      expect(entries(panel)).toHaveLength(4);
    });
    expect(entries(panel).map((entry) => entry.dataset.notificationId)).toEqual(
      [1, 2, 3, 4].map(notificationId),
    );
    expect(
      entries(panel).map((entry) => entry.hasAttribute("data-unread")),
    ).toEqual([true, true, false, false]);
    expect(entries(panel)[0]).toHaveTextContent(
      /^Critical.*Alert raised.*2 min ago/,
    );
    expect(within(panel).getByText("2 unread")).toBeVisible();
    expect(fake.listRequests).toHaveLength(1);
    expect(await axe(panel)).toHaveNoViolations();
  });

  it("marks one notification read, and the count follows", async () => {
    const fake = serve();
    const { user } = await renderShell();
    const panel = await openPanel(user);
    const subject = sampleNotifications[0]?.subject ?? "";

    await user.click(
      await within(panel).findByRole("button", {
        name: `Mark read: ${subject}`,
      }),
    );

    await waitFor(() => {
      expect(bell()).toHaveAccessibleName("Notifications, 1 unread");
    });
    expect(fake.markReadCalls).toEqual([notificationId(1)]);
    await waitFor(() => {
      expect(entries(panel)[0]).not.toHaveAttribute("data-unread");
    });
  });

  it("marks every notification read", async () => {
    const fake = serve();
    const { user } = await renderShell();
    const panel = await openPanel(user);

    await user.click(
      within(panel).getByRole("button", { name: "Mark all read" }),
    );

    await waitFor(() => {
      expect(bell()).toHaveAccessibleName("Notifications");
    });
    expect(fake.markAllCalls).toBe(1);
    expect(
      await screen.findByText("Marked 2 notifications read"),
    ).toBeVisible();
    expect(
      within(panel).getByRole("button", { name: "Mark all read" }),
    ).toBeDisabled();
  });

  it("opens a notification's target, marks it read and closes the panel", async () => {
    const fake = serve();
    const { router, user } = await renderShell();
    const panel = await openPanel(user);

    await user.click(
      within(panel).getByRole("link", {
        name: sampleNotifications[1]?.subject,
      }),
    );

    await waitFor(() => {
      expect(router.state.location.pathname).toBe("/alerts");
    });
    expect(router.state.location.search).toEqual({
      caseId: notificationCaseId,
    });
    expect(fake.markReadCalls).toEqual([notificationId(2)]);
    await waitFor(() => {
      expect(
        screen.queryByRole("region", { name: "Notifications" }),
      ).not.toBeInTheDocument();
    });
  });

  it("opens the inbox from the panel", async () => {
    serve();
    const { router, user } = await renderShell();
    const panel = await openPanel(user);

    await user.click(
      within(panel).getByRole("link", { name: "View all notifications" }),
    );

    await waitFor(() => {
      expect(router.state.location.pathname).toBe("/inbox");
    });
    expect(
      await screen.findByRole("heading", { level: 1, name: "Inbox" }),
    ).toBeVisible();
  });

  it("shows why the list failed to load, and loads it again with Try again", async () => {
    const fake = serve();
    let failing = true;
    server.use(
      http.get("/api/notifications/v1/notifications", () =>
        failing
          ? problemResponse(503, { title: "Service Unavailable" })
          : undefined,
      ),
    );
    const { user } = await renderShell();
    const panel = await openPanel(user);

    const alert = await within(panel).findByRole("alert");
    expect(alert).toHaveTextContent("(HTTP 503)");
    expect(entries(panel)).toHaveLength(0);
    expect(await axe(panel)).toHaveNoViolations();

    failing = false;
    await user.click(within(alert).getByRole("button", { name: "Try again" }));

    await waitFor(() => {
      expect(entries(panel)).toHaveLength(4);
    });
    expect(within(panel).queryByRole("alert")).toBeNull();
    expect(fake.listRequests).toHaveLength(1);
  });

  it("shows a missed appointment by its kind, without a severity, linking to the case's appointments", async () => {
    serve(new NotificationApiFake([buildMissedAppointmentNotification(9)]));
    const { user } = await renderShell();
    const panel = await openPanel(user);

    await waitFor(() => {
      expect(entries(panel)).toHaveLength(1);
    });
    const [entry] = entries(panel);
    expect(entry).toHaveTextContent(/^Appointment missed.*5 min ago/);
    expect(entry?.querySelector("[data-slot=status-badge]")).toBeNull();
    expect(
      within(panel).getByRole("link", {
        name: `[CareBridge] Missed follow-up visit on case ${notificationCaseId}`,
      }),
    ).toHaveAttribute("href", `/cases/${notificationCaseId}?tab=appointments`);
    expect(await axe(panel)).toHaveNoViolations();
  });

  it("is there for Ava too, who has no tasks", async () => {
    serve(new NotificationApiFake([buildNotification(9)]));
    await renderShell("/", demoPersonas.ava);

    await waitFor(() => {
      expect(bell()).toHaveAccessibleName("Notifications, 1 unread");
    });
    expect(
      within(screen.getByRole("navigation", { name: "Main" })).queryByRole(
        "link",
        { name: /^Tasks/ },
      ),
    ).not.toBeInTheDocument();
  });

  it("is not shown to a visitor who is not signed in", async () => {
    renderRoute("/");

    expect(
      await screen.findByRole("heading", { name: "You are not signed in" }),
    ).toBeVisible();
    expect(
      screen.queryByRole("button", { name: /^Notifications/ }),
    ).not.toBeInTheDocument();
  });

  it("counts a notification pushed by the hub at once", async () => {
    const fake = serve();
    await renderShell();
    await waitFor(() => {
      expect(bell()).toHaveAccessibleName("Notifications, 2 unread");
    });
    const [connection] = createdLiveConnections;
    await act(async () => {
      connection?.connect();
      await Promise.resolve();
    });

    const arrived = buildNotification(5, { minutesAgo: 0 });
    fake.receive(arrived);
    act(() => {
      connection?.emit("notificationReceived", {
        notificationId: arrived.id,
        alertId: arrived.alertId,
        caseId: arrived.caseId,
      });
    });

    await waitFor(() => {
      expect(bell()).toHaveAccessibleName("Notifications, 3 unread");
    });
    expect(
      within(screen.getByRole("navigation", { name: "Main" })).getByRole(
        "link",
        { name: /^Inbox/ },
      ),
    ).toHaveTextContent("Inbox (3)");
  });
});

describe("the inbox page", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(notificationFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  async function renderInbox(path = "/inbox") {
    const result = renderRoute(path, { user: demoPersonas.cora });
    await screen.findByRole(
      "heading",
      { level: 1, name: "Inbox" },
      { timeout: 5_000 },
    );
    return result;
  }

  function main() {
    return screen.getByRole("main");
  }

  it("lists every notification, and the unread ones only from the address", async () => {
    const fake = serve();
    const { router, user, container } = await renderInbox();

    await waitFor(() => {
      expect(entries(main())).toHaveLength(4);
    });
    expect(main()).toHaveTextContent("2 unread.");
    expect(await axe(container)).toHaveNoViolations();

    await user.click(
      within(screen.getByRole("navigation", { name: "Inbox views" })).getByRole(
        "link",
        { name: "Unread" },
      ),
    );

    await waitFor(() => {
      expect(router.state.location.search).toEqual({ unread: true });
    });
    await waitFor(() => {
      expect(entries(main())).toHaveLength(2);
    });
    expect(fake.listRequests.at(-1)?.searchParams.get("unread")).toBe("true");
  });

  it("pages with Load more", async () => {
    serve(
      new NotificationApiFake(
        Array.from({ length: 25 }, (_, index) =>
          buildNotification(index + 1, { minutesAgo: index + 1 }),
        ),
      ),
    );
    const { user } = await renderInbox();
    await waitFor(() => {
      expect(entries(main())).toHaveLength(20);
    });

    await user.click(screen.getByRole("button", { name: "Load more" }));

    await waitFor(() => {
      expect(entries(main())).toHaveLength(25);
    });
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
  });

  it("marks all read and says when there was nothing to mark", async () => {
    const fake = serve();
    const { user } = await renderInbox();
    await waitFor(() => {
      expect(entries(main())).toHaveLength(4);
    });

    await user.click(
      within(main()).getByRole("button", { name: "Mark all read" }),
    );

    await waitFor(() => {
      expect(main()).toHaveTextContent("Everything is read.");
    });
    expect(fake.notifications.every((n) => n.isRead)).toBe(true);
    expect(
      within(main()).getByRole("button", { name: "Mark all read" }),
    ).toBeDisabled();
  });

  it("says when the inbox is empty", async () => {
    await renderInbox("/inbox?unread=true");

    expect(
      await screen.findByRole("heading", {
        level: 2,
        name: "No notifications",
      }),
    ).toBeVisible();
  });
});
