import { act, screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  alertId,
  sampleAlerts,
} from "@/features/monitoring/testing/alert-fixtures";
import { AlertApiFake } from "@/features/monitoring/testing/alert-handlers";
import { fixtureNow } from "@/features/monitoring/testing/observation-fixtures";
import { exampleItemQueryOptions } from "@/shared/api/examples/sample-context/example-items";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { logoutHandler } from "@/shared/auth/testing/bff-session";
import type { CurrentUser } from "@/shared/auth/types";
import { stubLocationAssign } from "@/shared/testing/browser-apis";
import { server } from "@/test";
import { renderRoute } from "@/test/router";

// The shell as the root route renders it: the session's navigation, router navigation, breadcrumbs, sign-in,
// sign-out and the sign-in again when the session expires.

function mainNavigation() {
  return screen.getByRole("navigation", { name: "Main" });
}

async function renderSignedIn(path: string, user: CurrentUser) {
  const result = renderRoute(path, { user });
  await screen.findByRole("navigation", { name: "Main" });
  return result;
}

describe("navigation per persona (ADR-018 §4)", () => {
  const careTeam = [
    "Home",
    "Inbox",
    "Cases",
    "Alerts",
    "Tasks",
    "Appointments",
    "Insights",
  ];

  it.each([
    ["Cora", demoPersonas.cora, careTeam],
    ["Dr. Lee", demoPersonas.drLee, careTeam],
    ["Omar", demoPersonas.omar, [...careTeam, "Audit log", "Configuration"]],
    ["Ava", demoPersonas.ava, ["Home", "Inbox", "Audit log"]],
  ])(
    "shows %s exactly the screens their permissions allow",
    async (_name, user, expected) => {
      await renderSignedIn("/", user);

      expect(
        within(mainNavigation())
          .getAllByRole("link")
          .map((link) => link.textContent),
      ).toEqual(expected);
    },
  );

  it("shows an anonymous visitor no navigation, and the signed-out home page", async () => {
    renderRoute("/");

    expect(
      await screen.findByRole("heading", { name: "You are not signed in" }),
    ).toBeVisible();
    expect(
      screen.queryByRole("navigation", { name: "Main" }),
    ).not.toBeInTheDocument();
  });
});

describe("the shell on the router", () => {
  it("navigates with the router: no page load, the active item and breadcrumbs follow", async () => {
    const assign = stubLocationAssign();
    const { router, user } = await renderSignedIn("/", demoPersonas.cora);
    expect(
      await screen.findByRole("heading", { level: 1, name: "Welcome, Cora" }),
    ).toBeVisible();

    await user.click(
      within(mainNavigation()).getByRole("link", { name: "Alerts" }),
    );

    expect(
      await screen.findByRole("heading", { level: 1, name: "Alerts" }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe("/alerts");
    expect(
      within(mainNavigation()).getByRole("link", { name: "Alerts" }),
    ).toHaveAttribute("aria-current", "page");
    expect(
      within(screen.getByRole("navigation", { name: "Breadcrumb" })).getByText(
        "Alerts",
      ),
    ).toHaveAttribute("aria-current", "page");
    expect(assign).not.toHaveBeenCalled();
  });

  it("opens a screen from the command palette with the router", async () => {
    const { router, user } = await renderSignedIn("/", demoPersonas.omar);

    await user.keyboard("{Control>}k{/Control}");
    const palette = screen.getByRole("dialog", { name: "Command palette" });
    await user.type(
      within(palette).getByRole("combobox", { name: "Go to" }),
      "hash chain",
    );
    await user.keyboard("{Enter}");

    expect(
      await screen.findByRole("heading", { level: 1, name: "Audit log" }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe("/audit");
  });
});

describe("sign-in and sign-out", () => {
  it("signs in with a browser navigation to the BFF, back to the current page", async () => {
    const assign = stubLocationAssign();
    const { user } = renderRoute("/?welcome=1");

    await user.click(await screen.findByRole("button", { name: "Sign in" }));

    expect(assign).toHaveBeenCalledExactlyOnceWith(
      "/bff/login?returnUrl=%2F%3Fwelcome%3D1",
    );
  });

  it("signs out: POST /bff/logout with X-CSRF, then the identity provider's logout URL", async () => {
    const assign = stubLocationAssign();
    let csrf: string | null = null;
    server.use(
      http.post("/bff/logout", ({ request }) => {
        csrf = request.headers.get("X-CSRF");
      }),
      logoutHandler("/bff/logout/end-session?handle=abc"),
    );
    const { user } = await renderSignedIn("/cases", demoPersonas.cora);

    await user.click(
      screen.getByRole("button", { name: "Cora Care coordinator" }),
    );
    await user.click(screen.getByRole("menuitem", { name: "Sign out" }));

    await waitFor(() => {
      expect(assign).toHaveBeenCalledExactlyOnceWith(
        "/bff/logout/end-session?handle=abc",
      );
    });
    expect(csrf).toBe("1");
  });

  it("stays signed in and says so when the sign-out fails", async () => {
    const assign = stubLocationAssign();
    server.use(
      http.post("/bff/logout", () =>
        problemResponse(503, { title: "Service Unavailable" }),
      ),
    );
    const { user } = await renderSignedIn("/", demoPersonas.cora);

    await user.click(
      screen.getByRole("button", { name: "Cora Care coordinator" }),
    );
    await user.click(screen.getByRole("menuitem", { name: "Sign out" }));

    expect(await screen.findByText("Something went wrong")).toBeVisible();
    expect(assign).not.toHaveBeenCalled();
  });
});

describe("a session that ends while the app is open", () => {
  it("sends the user to the sign-in, once, back to the current page and filters", async () => {
    const assign = stubLocationAssign();
    server.use(
      http.get("/api/sample-context/v1/example-items/:id", () =>
        problemResponse(401, { title: "Unauthorized" }),
      ),
    );
    const { queryClient } = await renderSignedIn(
      "/cases?status=onHold&patientRef=PT-9000",
      demoPersonas.cora,
    );

    // Two queries fail with 401 at the same time, as a screen's queries would after the BFF session expired.
    const results = await Promise.allSettled([
      queryClient.query(exampleItemQueryOptions("item-1")),
      queryClient.query(exampleItemQueryOptions("item-2")),
    ]);

    expect(results.map((result) => result.status)).toEqual([
      "rejected",
      "rejected",
    ]);
    expect(assign).toHaveBeenCalledExactlyOnceWith(
      "/bff/login?returnUrl=%2Fcases%3Fstatus%3DonHold%26patientRef%3DPT-9000",
    );
  });
});

describe("the Alerts counter (#75)", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  function alertsLink() {
    return within(mainNavigation()).getByRole("link", { name: /^Alerts/ });
  }

  it("shows the open alerts, the critical ones first, and what they are", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
    server.use(...new AlertApiFake(sampleAlerts).handlers());
    await renderSignedIn("/", demoPersonas.cora);

    // jsdom drops the space before the visually hidden text; browsers keep it.
    await waitFor(() => {
      expect(alertsLink()).toHaveAccessibleName(
        /^Alerts ?\(5 open, 2 critical, 1 escalated\)$/,
      );
    });
    const urgent = alertsLink().parentElement?.querySelector("[data-urgent]");
    expect(urgent).toHaveTextContent("2");
  });

  it("shows no counter when nothing is open", async () => {
    const fake = new AlertApiFake();
    server.use(...fake.handlers());
    await renderSignedIn("/", demoPersonas.cora);

    await waitFor(() => {
      expect(fake.summaryRequests).toBe(1);
    });
    expect(alertsLink()).toHaveAccessibleName("Alerts");
  });

  it("is not read for a role without alerts.read", async () => {
    const fake = new AlertApiFake(sampleAlerts);
    server.use(...fake.handlers());
    await renderSignedIn("/", demoPersonas.ava);

    expect(await screen.findByRole("link", { name: "Inbox" })).toBeVisible();
    expect(fake.summaryRequests).toBe(0);
  });

  it("follows triage at once, every 30 seconds, and when the window regains focus", async () => {
    vi.useFakeTimers({ toFake: ["Date", "setInterval", "clearInterval"] });
    vi.setSystemTime(new Date(fixtureNow));
    const fake = new AlertApiFake(sampleAlerts);
    server.use(...fake.handlers());
    const { user } = await renderSignedIn("/alerts", demoPersonas.cora);
    await waitFor(() => {
      expect(alertsLink()).toHaveAccessibleName(/\(5 open/);
    });

    // Triage on this screen reads it again.
    await user.click(
      await screen.findByRole("button", {
        name: "Acknowledge: High systolic blood pressure",
      }),
    );
    await waitFor(() => {
      expect(alertsLink()).toHaveAccessibleName(/\(4 open/);
    });

    // A colleague's change shows within 30 seconds.
    fake.changeElsewhere(alertId(5), { status: "acknowledged" });
    const requests = fake.summaryRequests;
    await act(() => vi.advanceTimersByTimeAsync(30_000));
    await waitFor(() => {
      expect(alertsLink()).toHaveAccessibleName(/\(3 open/);
    });
    expect(fake.summaryRequests).toBeGreaterThan(requests);

    // And when the user comes back to the window, once the counter is 10 seconds old.
    fake.changeElsewhere(alertId(6), { status: "acknowledged" });
    vi.setSystemTime(Date.now() + 11_000);
    act(() => {
      window.dispatchEvent(new Event("visibilitychange"));
    });
    await waitFor(() => {
      expect(alertsLink()).toHaveAccessibleName(/\(2 open/);
    });
  });
});
