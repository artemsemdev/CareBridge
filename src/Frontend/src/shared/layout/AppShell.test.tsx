import { render, screen, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import type { ComponentProps } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { AppShell, MAIN_CONTENT_ID } from "@/shared/layout/AppShell";
import { stubLayoutApis, stubMatchMedia } from "@/shared/testing/browser-apis";
import { DARK_CLASS } from "@/shared/theme/theme";
import { ThemeProvider } from "@/shared/theme/ThemeProvider";
import { axe } from "@/test";

// The shell's behavior in jsdom. Its look, both themes and the real-browser axe checks are in AppShell.stories.tsx.

type ShellProps = Partial<ComponentProps<typeof AppShell>>;

function renderShell(props: ShellProps = {}) {
  const user = userEvent.setup();
  const result = render(
    <ThemeProvider storage={null}>
      <AppShell user={demoPersonas.cora} currentPath="/" {...props}>
        {props.children ?? <h1>Page</h1>}
      </AppShell>
    </ThemeProvider>,
  );
  return { user, ...result };
}

function mainNavigation() {
  return screen.getByRole("navigation", { name: "Main" });
}

beforeEach(() => {
  stubMatchMedia();
  stubLayoutApis();
  document.documentElement.classList.remove(DARK_CLASS);
});

describe("AppShell", () => {
  it("shows the navigation the user's permissions allow", () => {
    renderShell({ user: demoPersonas.ava });

    const links = within(mainNavigation()).getAllByRole("link");
    expect(links.map((link) => link.textContent)).toEqual([
      "Home",
      "Inbox",
      "Audit log",
    ]);
  });

  it("marks the current screen and shows it as the breadcrumb", () => {
    renderShell({ currentPath: "/cases/42" });

    expect(
      within(mainNavigation()).getByRole("link", { name: "Cases" }),
    ).toHaveAttribute("aria-current", "page");
    expect(
      within(screen.getByRole("navigation", { name: "Breadcrumb" })).getByText(
        "Cases",
      ),
    ).toHaveAttribute("aria-current", "page");
  });

  it("shows the counters, with the number in the link's name", () => {
    renderShell({ counts: { alerts: 3, inbox: 120, tasks: 0 } });
    const nav = mainNavigation();

    // jsdom's accessible name drops the space before the visually hidden count ("Alerts(3)"); browsers keep it, as
    // the Storybook tests check.
    expect(
      within(nav).getByRole("link", { name: /^Alerts ?\(3\)$/ }),
    ).toBeVisible();
    expect(
      within(nav).getByRole("link", { name: /^Inbox ?\(120\)$/ }),
    ).toBeVisible();
    expect(within(nav).getByText("99+")).toHaveAttribute("aria-hidden", "true");
    expect(within(nav).getByRole("link", { name: "Tasks" })).toBeVisible();
  });

  it("shows an urgent part of a counter first, and says what the counter means", () => {
    renderShell({
      counts: {
        alerts: { count: 7, urgent: 2, description: "7 open, 2 critical" },
        inbox: { count: 0 },
      },
    });
    const nav = mainNavigation();

    const alerts = within(nav).getByRole("link", {
      name: /^Alerts ?\(7 open, 2 critical\)$/,
    });
    const badge = alerts.parentElement?.querySelector("[data-urgent]");
    expect(badge).toHaveTextContent("2");
    expect(badge?.parentElement).toHaveTextContent(/^27$/);
    expect(badge?.parentElement).toHaveAttribute("aria-hidden", "true");
    expect(within(nav).getByRole("link", { name: "Inbox" })).toBeVisible();
  });

  it("renders the page in the main landmark, which the skip link focuses", async () => {
    const { user } = renderShell();
    const main = screen.getByRole("main");

    expect(main).toHaveAttribute("id", MAIN_CONTENT_ID);
    expect(within(main).getByRole("heading", { name: "Page" })).toBeVisible();

    await user.click(screen.getByRole("link", { name: "Skip to content" }));
    expect(main).toHaveFocus();
  });

  it("opens the command palette with Ctrl+K and navigates to the chosen screen", async () => {
    const onNavigate = vi.fn();
    const { user } = renderShell({ onNavigate });

    await user.keyboard("{Control>}k{/Control}");
    const palette = screen.getByRole("dialog", { name: "Command palette" });
    await user.type(
      within(palette).getByRole("combobox", { name: "Go to" }),
      "triage",
    );
    await user.keyboard("{Enter}");

    expect(onNavigate).toHaveBeenCalledWith("/alerts");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("follows sidebar and breadcrumb links through onNavigate, not a page load", async () => {
    const onNavigate = vi.fn();
    const { user } = renderShell({
      onNavigate,
      currentPath: "/cases",
      breadcrumbs: [{ label: "Cases", href: "/cases" }, { label: "CB-1042" }],
    });

    await user.click(
      within(mainNavigation()).getByRole("link", { name: "Alerts" }),
    );
    await user.click(
      within(screen.getByRole("navigation", { name: "Breadcrumb" })).getByRole(
        "link",
        { name: "Cases" },
      ),
    );
    await user.click(screen.getByRole("link", { name: /CareBridge/ }));

    expect(onNavigate.mock.calls).toEqual([["/alerts"], ["/cases"], ["/"]]);
  });

  /**
   * Clicks the link and returns whether the shell prevented the browser's own navigation. A listener on the document
   * records that, then prevents it itself, because jsdom cannot load another document.
   */
  function clickPrevented(link: HTMLElement, init: MouseEventInit = {}) {
    let prevented: boolean | undefined;
    const record = (event: Event) => {
      prevented = event.defaultPrevented;
      event.preventDefault();
    };
    document.addEventListener("click", record);
    link.dispatchEvent(
      new MouseEvent("click", { bubbles: true, cancelable: true, ...init }),
    );
    document.removeEventListener("click", record);
    return prevented;
  }

  it("leaves a click with a modifier key to the browser (new tab, new window)", () => {
    const onNavigate = vi.fn();
    renderShell({ onNavigate });
    const link = within(mainNavigation()).getByRole("link", { name: "Tasks" });

    expect(clickPrevented(link)).toBe(true);
    for (const modifier of [
      { ctrlKey: true },
      { metaKey: true },
      { shiftKey: true },
      { altKey: true },
      { button: 1 },
    ]) {
      expect(clickPrevented(link, modifier)).toBe(false);
    }
    expect(onNavigate).toHaveBeenCalledOnce();
  });

  it("keeps plain links without onNavigate", () => {
    renderShell();

    expect(
      clickPrevented(
        within(mainNavigation()).getByRole("link", { name: "Tasks" }),
      ),
    ).toBe(false);
  });

  it("closes the sidebar sheet on a small screen once a link is followed", async () => {
    vi.stubGlobal("innerWidth", 500);
    const onNavigate = vi.fn();
    const { user } = renderShell({ onNavigate });

    await user.click(
      within(screen.getByRole("banner")).getByRole("button", {
        name: "Toggle Sidebar",
      }),
    );
    const sheet = await screen.findByRole("dialog", { name: "Sidebar" });
    await user.click(within(sheet).getByRole("link", { name: "Alerts" }));

    expect(onNavigate).toHaveBeenCalledWith("/alerts");
    expect(
      screen.queryByRole("dialog", { name: "Sidebar" }),
    ).not.toBeInTheDocument();
  });

  it("opens the command palette from the header button", async () => {
    const { user } = renderShell({ user: demoPersonas.ava });

    await user.click(screen.getByRole("button", { name: /Go to…/ }));
    const palette = screen.getByRole("dialog", { name: "Command palette" });

    expect(
      within(palette)
        .getAllByRole("option")
        .map((option) => option.textContent),
    ).toEqual(["Home", "Inbox", "Audit log"]);
  });

  it("shows who is signed in, switches the theme and signs out from the user menu", async () => {
    const onSignOut = vi.fn();
    const { user } = renderShell({ onSignOut });

    await user.click(
      screen.getByRole("button", { name: "Cora Care coordinator" }),
    );
    await user.click(screen.getByRole("menuitemradio", { name: "Dark" }));
    expect(document.documentElement).toHaveClass(DARK_CLASS);

    await user.click(
      screen.getByRole("button", { name: "Cora Care coordinator" }),
    );
    await user.click(screen.getByRole("menuitem", { name: "Sign out" }));
    expect(onSignOut).toHaveBeenCalledOnce();
  });

  it("offers no sign-out without a handler", async () => {
    const { user } = renderShell();

    await user.click(
      screen.getByRole("button", { name: "Cora Care coordinator" }),
    );

    expect(
      screen.queryByRole("menuitem", { name: "Sign out" }),
    ).not.toBeInTheDocument();
  });

  it("collapses the sidebar from the header", async () => {
    const { user } = renderShell();
    const toggle = within(screen.getByRole("banner")).getByRole("button", {
      name: "Toggle Sidebar",
    });
    const sidebar = document.querySelector('[data-slot="sidebar"]');

    expect(sidebar).toHaveAttribute("data-state", "expanded");
    await user.click(toggle);
    expect(sidebar).toHaveAttribute("data-state", "collapsed");
  });

  it("shows a signed-out visitor no navigation, only the theme and sign-in", async () => {
    const onSignIn = vi.fn();
    const { user } = renderShell({ user: null, onSignIn });

    expect(
      screen.queryByRole("navigation", { name: "Main" }),
    ).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Color theme" })).toBeVisible();

    await user.click(screen.getByRole("button", { name: "Sign in" }));
    expect(onSignIn).toHaveBeenCalledOnce();

    await user.keyboard("{Control>}k{/Control}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("keeps the navigation when the page fails", () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    function FailingPage(): never {
      throw new Error("Render failed");
    }

    renderShell({ children: <FailingPage /> });

    expect(
      within(screen.getByRole("main")).getByRole("alert"),
    ).toHaveTextContent("Something went wrong");
    expect(mainNavigation()).toBeVisible();
  });

  it.each([
    ["Cora", demoPersonas.cora],
    ["Ava", demoPersonas.ava],
    ["a signed-out visitor", null],
  ])("has no axe violations for %s", async (_name, persona) => {
    const { container } = renderShell({ user: persona });

    expect(await axe(container)).toHaveNoViolations();
  });
});
