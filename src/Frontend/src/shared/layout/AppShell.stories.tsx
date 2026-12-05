import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, waitFor, within } from "storybook/test";
import { ApiError } from "@/shared/api";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { profilesFor } from "@/shared/demo/persona-profiles";
import { SyntheticDataBanner } from "@/shared/demo/SyntheticDataBanner";
import { AppShell } from "@/shared/layout/AppShell";
import { SeverityBadge } from "@/shared/ui/status-badge";

/** Stand-in page content: the shell's stories are about the frame, not the page. */
function PlaceholderPage({ title }: { title: string }) {
  return (
    <div className="flex max-w-3xl flex-col gap-3">
      <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
      <p className="text-muted-foreground">
        Synthetic page content. These stories show the shell around a screen,
        not the screen.
      </p>
      <div className="flex flex-wrap gap-2">
        <SeverityBadge severity="critical" />
        <SeverityBadge severity="high" />
        <SeverityBadge severity="medium" />
        <SeverityBadge severity="informational" />
      </div>
    </div>
  );
}

function ThrowingPage(): never {
  throw new ApiError({
    status: 404,
    title: "The case could not be loaded",
    detail: "No case with this ID exists, or it was closed and archived.",
    traceId: "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  });
}

const meta = {
  title: "Shell/AppShell",
  component: AppShell,
  parameters: { layout: "fullscreen" },
  args: {
    user: demoPersonas.cora,
    currentPath: "/",
    counts: { inbox: 3, alerts: 4, tasks: 12 },
    onNavigate: fn(),
    onSignIn: fn(),
    onSignOut: fn(),
    children: <PlaceholderPage title="Home" />,
  },
} satisfies Meta<typeof AppShell>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The care coordinator: the whole caseload workflow, no audit or administration. */
export const Cora: Story = {
  tags: ["visual"],
  args: {
    currentPath: "/alerts",
    children: <PlaceholderPage title="Alerts" />,
  },
  play: async ({ canvas }) => {
    const nav = within(canvas.getByRole("navigation", { name: "Main" }));
    for (const label of [
      "Home",
      "Inbox",
      "Cases",
      "Tasks",
      "Appointments",
      "Insights",
    ]) {
      await expect(
        nav.getByRole("link", { name: new RegExp(`^${label}`) }),
      ).toBeVisible();
    }
    await expect(nav.getByRole("link", { name: "Alerts (4)" })).toHaveAttribute(
      "aria-current",
      "page",
    );
    await expect(
      nav.queryByRole("link", { name: /Audit log/ }),
    ).not.toBeInTheDocument();
    await expect(
      nav.queryByRole("link", { name: /Configuration/ }),
    ).not.toBeInTheDocument();
  },
};

/**
 * The Alerts counter as the queue's summary sets it (#75): the open alerts, with the critical ones first in a solid
 * critical pill with an icon (not only a colour), and in the link's name what the numbers mean.
 */
export const AlertCounter: Story = {
  tags: ["visual"],
  args: {
    currentPath: "/cases",
    counts: {
      inbox: 3,
      alerts: {
        count: 7,
        urgent: 2,
        description: "7 open, 2 critical, 1 escalated",
      },
    },
    children: <PlaceholderPage title="Cases" />,
  },
  play: async ({ canvas }) => {
    const nav = within(canvas.getByRole("navigation", { name: "Main" }));
    const alerts = nav.getByRole("link", {
      name: "Alerts (7 open, 2 critical, 1 escalated)",
    });
    await expect(alerts).toBeVisible();
    const urgent = alerts.parentElement?.querySelector("[data-urgent]");
    await expect(urgent).toHaveTextContent("2");
    await expect(urgent?.querySelector("svg")).not.toBeNull();
  },
};

/** The clinician: clinical review, without audit or administration. */
export const DrLee: Story = {
  name: "Dr. Lee",
  tags: ["visual"],
  args: {
    user: demoPersonas.drLee,
    currentPath: "/cases",
    counts: { inbox: 1, alerts: 2 },
    children: <PlaceholderPage title="Cases" />,
  },
  play: async ({ canvas }) => {
    const nav = within(canvas.getByRole("navigation", { name: "Main" }));
    await expect(nav.getByRole("link", { name: /^Cases/ })).toBeVisible();
    await expect(nav.getByRole("link", { name: /^Alerts/ })).toBeVisible();
    await expect(
      nav.queryByRole("link", { name: /Audit log/ }),
    ).not.toBeInTheDocument();
    await expect(
      nav.queryByRole("link", { name: /Configuration/ }),
    ).not.toBeInTheDocument();
  },
};

/** The operations manager: oversight and configuration, plus the audit log. */
export const Omar: Story = {
  tags: ["visual"],
  args: {
    user: demoPersonas.omar,
    currentPath: "/insights",
    counts: { inbox: 7, alerts: 128, tasks: 41 },
    children: <PlaceholderPage title="Insights" />,
  },
  play: async ({ canvas }) => {
    const nav = within(canvas.getByRole("navigation", { name: "Main" }));
    await expect(nav.getByRole("link", { name: /^Audit log/ })).toBeVisible();
    await expect(
      nav.getByRole("link", { name: /^Configuration/ }),
    ).toBeVisible();
    // Counters above 99 are shortened on screen; the accessible name keeps the number.
    await expect(nav.getByRole("link", { name: "Alerts (128)" })).toBeVisible();
    await expect(canvas.getByText("99+")).toBeVisible();
  },
};

/** The auditor: only the audit log and her inbox, no case data (separation of duties, ADR-018 §4). */
export const Ava: Story = {
  tags: ["visual"],
  args: {
    user: demoPersonas.ava,
    currentPath: "/audit",
    counts: { inbox: 2 },
    children: <PlaceholderPage title="Audit log" />,
  },
  play: async ({ canvas }) => {
    const nav = within(canvas.getByRole("navigation", { name: "Main" }));
    await expect(
      nav.getAllByRole("link").map((link) => link.textContent),
    ).toEqual(["Home", "Inbox (2)", "Audit log"]);
  },
};

/** Nobody signed in: no navigation, only the app's name, the theme choice and the sign-in button. */
export const SignedOut: Story = {
  tags: ["visual"],
  args: {
    user: null,
    children: <PlaceholderPage title="Welcome" />,
  },
  play: async ({ canvas, userEvent, args }) => {
    await expect(
      canvas.queryByRole("navigation", { name: "Main" }),
    ).not.toBeInTheDocument();
    await userEvent.click(canvas.getByRole("button", { name: "Sign in" }));
    await expect(args.onSignIn).toHaveBeenCalledOnce();
  },
};

/** The user menu shows who is signed in, switches the theme and signs out. */
export const UserMenu: Story = {
  play: async ({ canvas, userEvent, args }) => {
    const html = document.documentElement;
    const startedDark = html.classList.contains("dark");

    await userEvent.click(
      canvas.getByRole("button", { name: "Cora Care coordinator" }),
    );
    const menu = await screen.findByRole("menu");
    await waitFor(() =>
      expect(within(menu).getByText("Care coordinator")).toBeVisible(),
    );
    await userEvent.click(
      within(menu).getByRole("menuitemradio", {
        name: startedDark ? "Light" : "Dark",
      }),
    );
    await waitFor(() =>
      expect(html.classList.contains("dark")).toBe(!startedDark),
    );
    await waitFor(() =>
      expect(screen.queryByRole("menu")).not.toBeInTheDocument(),
    );

    await userEvent.click(
      canvas.getByRole("button", { name: "Cora Care coordinator" }),
    );
    await userEvent.click(
      await screen.findByRole("menuitem", { name: "Sign out" }),
    );
    await expect(args.onSignOut).toHaveBeenCalledOnce();
    await waitFor(() =>
      expect(screen.queryByRole("menu")).not.toBeInTheDocument(),
    );
  },
};

/**
 * A demo (#100): the synthetic-data banner above the header, and the user menu's product tour and persona switcher,
 * which offers the other personas and signs out to switch.
 */
export const DemoMode: Story = {
  args: {
    notice: <SyntheticDataBanner lastResetAt="2026-12-05T06:00:00Z" />,
    onStartTour: fn(),
    switchPersonas: profilesFor(["dr-lee", "omar", "ava"]),
    onSwitchPersona: fn(),
  },
  play: async ({ canvas, userEvent, args }) => {
    await expect(
      canvas.getByRole("region", { name: "Synthetic data notice" }),
    ).toHaveTextContent("Demo data last reset 5 Dec 2026, 06:00 UTC");

    await userEvent.click(
      canvas.getByRole("button", { name: "Cora Care coordinator" }),
    );
    const switcher = await screen.findByRole("group", {
      name: "Switch persona",
    });
    await expect(
      within(switcher)
        .getAllByRole("menuitem")
        .map((item) => item.textContent),
    ).toEqual([
      "Dr. Lee (Clinician)",
      "Omar (Operations manager)",
      "Ava (Auditor)",
    ]);
    await userEvent.click(
      within(switcher).getByRole("menuitem", { name: "Ava (Auditor)" }),
    );
    await expect(args.onSwitchPersona).toHaveBeenCalledWith("ava");
    await waitFor(() =>
      expect(screen.queryByRole("menu")).not.toBeInTheDocument(),
    );

    await userEvent.click(
      canvas.getByRole("button", { name: "Cora Care coordinator" }),
    );
    await userEvent.click(
      await screen.findByRole("menuitem", { name: "Take the product tour" }),
    );
    // The tour starts once the menu has closed, so the focus can move into it.
    await waitFor(() =>
      expect(screen.queryByRole("menu")).not.toBeInTheDocument(),
    );
    await waitFor(() => expect(args.onStartTour).toHaveBeenCalledOnce());
  },
};

/** ⌘K / Ctrl+K opens the command palette, which finds screens by name or keyword. */
export const CommandPalette: Story = {
  play: async ({ userEvent, args }) => {
    await userEvent.keyboard("{Control>}k{/Control}");
    const dialog = await screen.findByRole("dialog", {
      name: "Command palette",
    });
    await userEvent.type(
      within(dialog).getByRole("combobox", { name: "Go to" }),
      "triage",
    );
    const options = within(dialog).getAllByRole("option");
    await expect(options.map((option) => option.textContent)).toEqual([
      "Alerts",
    ]);
    await userEvent.keyboard("{Enter}");
    await expect(args.onNavigate).toHaveBeenCalledWith("/alerts");
    await waitFor(() =>
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument(),
    );
  },
};

/** The header button opens the palette too; it lists only the screens the user may open. */
export const CommandPaletteForAva: Story = {
  args: { user: demoPersonas.ava },
  play: async ({ canvas, userEvent }) => {
    await userEvent.click(canvas.getByRole("button", { name: /Go to/ }));
    const dialog = await screen.findByRole("dialog", {
      name: "Command palette",
    });
    await expect(
      within(dialog)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual(["Home", "Inbox", "Audit log"]);
    await userEvent.keyboard("{Escape}");
    await waitFor(() =>
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument(),
    );
  },
};

/** The first Tab stop is the skip link, which moves the focus to the main content. */
export const SkipLink: Story = {
  play: async ({ canvas, userEvent }) => {
    await userEvent.tab();
    const skipLink = canvas.getByRole("link", { name: "Skip to content" });
    await expect(skipLink).toHaveFocus();
    await userEvent.keyboard("{Enter}");
    await expect(canvas.getByRole("main")).toHaveFocus();
  },
};

/** The sidebar collapses to icons (the header's toggle button, or ⌘B / Ctrl+B). */
export const CollapsedSidebar: Story = {
  play: async ({ canvas, canvasElement, userEvent }) => {
    await userEvent.click(
      within(canvas.getByRole("banner")).getByRole("button", {
        name: "Toggle Sidebar",
      }),
    );
    await waitFor(() =>
      expect(
        canvasElement.querySelector(
          '[data-slot="sidebar"][data-state="collapsed"]',
        ),
      ).not.toBeNull(),
    );
  },
};

/** A page that fails while rendering shows its problem details; the navigation stays usable. */
export const PageError: Story = {
  args: { children: <ThrowingPage /> },
  play: async ({ canvas }) => {
    const alert = await canvas.findByRole("alert");
    await expect(
      within(alert).getByText("The case could not be loaded"),
    ).toBeVisible();
    await expect(
      within(alert).getByText(/00-4bf92f3577b34da6a3ce929d0e0e4736/),
    ).toBeVisible();
    await expect(
      canvas.getByRole("navigation", { name: "Main" }),
    ).toBeVisible();
  },
};
