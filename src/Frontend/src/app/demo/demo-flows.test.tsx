import { screen, waitFor, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { afterEach, describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { logoutHandler } from "@/shared/auth/testing/bff-session";
import {
  isTourPending,
  markTourPending,
  pendingPersona,
  setPendingPersona,
} from "@/shared/demo/demo-session";
import {
  allDemoPersonaKeys,
  demoPersonasHandler,
  demoSignInHandler,
  demoStatusHandler,
} from "@/shared/demo/testing/demo-handlers";
import { stubLocationAssign } from "@/shared/testing/browser-apis";
import { server } from "@/test";
import { renderRoute } from "@/test/router";

// The demo (#100) on the whole app: the persona landing page and its one-click sign-in, the persona switcher, the
// product tour and the synthetic-data banner.

afterEach(() => {
  sessionStorage.clear();
});

function syntheticDataNotice() {
  return screen.getByRole("region", { name: "Synthetic data notice" });
}

describe("the landing page", () => {
  it("is the signed-out home page while the BFF's demo sign-in is off", async () => {
    renderRoute("/");

    expect(
      await screen.findByRole("heading", { name: "You are not signed in" }),
    ).toBeVisible();
    expect(
      screen.queryByRole("list", { name: "Demo personas" }),
    ).not.toBeInTheDocument();
    expect(syntheticDataNotice()).toHaveTextContent(
      "Synthetic data — not a medical device",
    );
  });

  it("signs a persona in with one click: the BFF's callback, then the tour", async () => {
    const assign = stubLocationAssign();
    const received: unknown[] = [];
    server.use(
      demoPersonasHandler(allDemoPersonaKeys),
      demoSignInHandler(
        { redirectUrl: "/signin-oidc?code=c-1&state=s-1" },
        received,
      ),
    );
    const { user } = renderRoute("/");

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "Explore CareBridge",
      }),
    ).toBeVisible();
    await user.click(
      screen.getByRole("button", { name: "Sign in as Dr. Lee" }),
    );

    await waitFor(() => {
      expect(assign).toHaveBeenCalledExactlyOnceWith(
        "/signin-oidc?code=c-1&state=s-1",
      );
    });
    expect(received).toEqual([{ persona: "dr-lee", returnUrl: "/" }]);
    expect(isTourPending()).toBe(true);
  });

  it("says which persona could not be signed in, and stays", async () => {
    const assign = stubLocationAssign();
    server.use(
      demoPersonasHandler(allDemoPersonaKeys),
      demoSignInHandler({ status: 502 }),
    );
    const { user } = renderRoute("/");

    await user.click(
      await screen.findByRole("button", { name: "Sign in as Omar" }),
    );

    expect(
      await screen.findByText("Omar could not be signed in"),
    ).toBeVisible();
    expect(assign).not.toHaveBeenCalled();
    expect(
      screen.getByRole("button", { name: "Sign in as Omar" }),
    ).toBeEnabled();
  });

  it("offers the sign-in form too", async () => {
    const assign = stubLocationAssign();
    server.use(demoPersonasHandler(allDemoPersonaKeys));
    const { user } = renderRoute("/");

    await user.click(
      await screen.findByRole("button", {
        name: "Sign in with a user name and password",
      }),
    );

    expect(assign).toHaveBeenCalledExactlyOnceWith("/bff/login?returnUrl=%2F");
  });
});

describe("the persona switcher", () => {
  it("offers the other personas in the user menu, and signs out to switch", async () => {
    const assign = stubLocationAssign();
    server.use(
      demoPersonasHandler(allDemoPersonaKeys),
      logoutHandler("/bff/logout/end-session?handle=abc"),
    );
    const { user } = renderRoute("/", { user: demoPersonas.cora });

    await user.click(
      await screen.findByRole("button", { name: "Cora Care coordinator" }),
    );
    const switcher = await screen.findByRole("group", {
      name: "Switch persona",
    });
    expect(
      within(switcher)
        .getAllByRole("menuitem")
        .map((item) => item.textContent),
    ).toEqual([
      "Dr. Lee (Clinician)",
      "Omar (Operations manager)",
      "Ava (Auditor)",
    ]);
    await user.click(
      within(switcher).getByRole("menuitem", { name: "Dr. Lee (Clinician)" }),
    );

    await waitFor(() => {
      expect(assign).toHaveBeenCalledExactlyOnceWith(
        "/bff/logout/end-session?handle=abc",
      );
    });
    expect(pendingPersona()).toBe("dr-lee");
  });

  it("signs the chosen persona in once the sign-out is back on the landing page", async () => {
    const assign = stubLocationAssign();
    const received: unknown[] = [];
    setPendingPersona("omar");
    server.use(
      demoPersonasHandler(allDemoPersonaKeys),
      demoSignInHandler({ redirectUrl: "/signin-oidc?code=c-2" }, received),
    );
    renderRoute("/");

    await waitFor(() => {
      expect(assign).toHaveBeenCalledExactlyOnceWith("/signin-oidc?code=c-2");
    });
    expect(received).toEqual([{ persona: "omar", returnUrl: "/" }]);
    expect(pendingPersona()).toBeNull();
  });

  it("forgets the switch when the sign-out fails", async () => {
    stubLocationAssign();
    server.use(
      demoPersonasHandler(allDemoPersonaKeys),
      http.post("/bff/logout", () => new HttpResponse(null, { status: 503 })),
    );
    const { user } = renderRoute("/", { user: demoPersonas.cora });

    await user.click(
      await screen.findByRole("button", { name: "Cora Care coordinator" }),
    );
    await user.click(
      await screen.findByRole("menuitem", { name: "Ava (Auditor)" }),
    );

    expect(await screen.findByText("Something went wrong")).toBeVisible();
    expect(pendingPersona()).toBeNull();
  });

  it("is not in the menu without the demo sign-in", async () => {
    const { user } = renderRoute("/", { user: demoPersonas.cora });

    await user.click(
      await screen.findByRole("button", { name: "Cora Care coordinator" }),
    );

    expect(
      await screen.findByRole("menuitem", { name: "Sign out" }),
    ).toBeVisible();
    expect(
      screen.queryByRole("group", { name: "Switch persona" }),
    ).not.toBeInTheDocument();
  });
});

describe("the product tour", () => {
  it("starts from the user menu, ends with Escape and starts again", async () => {
    const { user } = renderRoute("/", { user: demoPersonas.cora });

    await user.click(
      await screen.findByRole("button", { name: "Cora Care coordinator" }),
    );
    await user.click(
      await screen.findByRole("menuitem", { name: "Take the product tour" }),
    );

    const tour = await screen.findByRole("dialog", { name: "Welcome, Cora" });
    expect(tour).toHaveTextContent("Product tour · Step 1 of 7");
    // The focus moves into the tour, not back to the menu's button.
    await waitFor(() => {
      expect(within(tour).getByRole("button", { name: "Next" })).toHaveFocus();
    });
    await user.click(within(tour).getByRole("button", { name: "Next" }));
    expect(
      screen.getByRole("dialog", { name: "Cases: your caseload" }),
    ).toBeVisible();

    await user.keyboard("{Escape}");
    await waitFor(() => {
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    await user.click(
      screen.getByRole("button", { name: "Cora Care coordinator" }),
    );
    await user.click(
      await screen.findByRole("menuitem", { name: "Take the product tour" }),
    );
    expect(
      await screen.findByRole("dialog", { name: "Welcome, Cora" }),
    ).toBeVisible();
  });

  it("starts by itself once after a one-click sign-in", async () => {
    markTourPending();
    renderRoute("/", { user: demoPersonas.ava });

    expect(
      await screen.findByRole("dialog", { name: "Welcome, Ava" }),
    ).toHaveTextContent("Step 1 of 5");
    expect(isTourPending()).toBe(false);
  });

  it("does not start by itself after a normal sign-in", async () => {
    renderRoute("/", { user: demoPersonas.cora });

    expect(
      await screen.findByRole("heading", { level: 1, name: "Welcome, Cora" }),
    ).toBeVisible();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });
});

describe("the synthetic-data banner", () => {
  it("shows the demo data's last reset from the BFF on every page", async () => {
    server.use(
      demoStatusHandler({
        lastResetAt: "2026-12-05T06:00:00Z",
        seed: 42,
        synthetic: true,
      }),
    );
    renderRoute("/", { user: demoPersonas.cora });

    await waitFor(() => {
      expect(syntheticDataNotice()).toHaveTextContent(
        "Demo data last reset 5 Dec 2026, 06:00 UTC",
      );
    });
  });

  it("shows without a reset time when the BFF reports no status", async () => {
    renderRoute("/", { user: demoPersonas.cora });

    await screen.findByRole("navigation", { name: "Main" });
    expect(syntheticDataNotice()).toHaveTextContent(
      "Synthetic data — not a medical device",
    );
    expect(syntheticDataNotice()).not.toHaveTextContent("last reset");
  });
});
