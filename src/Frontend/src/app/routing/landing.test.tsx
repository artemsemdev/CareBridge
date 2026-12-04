import { screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { renderRoute } from "@/test/router";

// Where each persona lands when the app opens at `/` (#87, `landingByRole` in src/shared/layout/navigation.ts): the
// operations manager on the dashboard, every other role on Home. The sign-in returns to `/`, so this is also where each
// persona arrives after signing in.

describe("the landing page", () => {
  it("takes the operations manager from / to the dashboard, replacing / in the history", async () => {
    const { router } = renderRoute("/", { user: demoPersonas.omar });

    expect(
      await screen.findByRole(
        "heading",
        { level: 1, name: "Insights" },
        { timeout: 5_000 },
      ),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe("/insights");
    expect(router.history.length).toBe(1);
    // Home stays in his navigation and leads to the same place.
    const nav = screen.getByRole("navigation", { name: "Main" });
    expect(within(nav).getByRole("link", { name: "Home" })).toHaveAttribute(
      "href",
      "/",
    );
  });

  it.each<[string, CurrentUser]>([
    ["Cora", demoPersonas.cora],
    ["Dr. Lee", demoPersonas.drLee],
    ["Ava", demoPersonas.ava],
  ])("leaves %s on Home", async (name, user) => {
    const { router } = renderRoute("/", { user });

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: `Welcome, ${name}`,
      }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe("/");
  });

  it("leaves a signed-out visitor on the signed-out home page", async () => {
    const { router } = renderRoute("/");

    expect(
      await screen.findByRole("heading", { name: "You are not signed in" }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe("/");
  });

  it("keeps the dashboard from the auditor, who lacks insights.read", async () => {
    const { router } = renderRoute("/insights", { user: demoPersonas.ava });

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "You do not have access to this page",
      }),
    ).toBeVisible();
    expect(
      screen.getByText(/Your role does not include Insights/),
    ).toBeVisible();
    await waitFor(() => {
      expect(router.state.location.pathname).toBe("/insights");
    });
    expect(
      within(screen.getByRole("navigation", { name: "Main" })).queryByRole(
        "link",
        { name: "Insights" },
      ),
    ).not.toBeInTheDocument();
  });
});
