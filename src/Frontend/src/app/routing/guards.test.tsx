import { screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { hasPermission } from "@/shared/auth/permissions";
import { navigation } from "@/shared/layout/navigation";
import { stubLocationAssign } from "@/shared/testing/browser-apis";
import { axe } from "@/test";
import { renderRoute } from "@/test/router";

// The route guards (src/app/routing/guards.ts) through the real router, routes and shell, on a memory history.

/** The h1 of every guarded screen: the item's label (Cases is the skeleton list, the others are placeholders). */
function screenHeading(label: string) {
  return screen.findByRole("heading", { level: 1, name: label });
}

describe("route guards", () => {
  it("sends an anonymous visitor to the sign-in, back to the same path and query", async () => {
    const assign = stubLocationAssign();

    renderRoute("/cases?status=active&patientRef=PT-9000");

    await waitFor(() => {
      expect(assign).toHaveBeenCalledExactlyOnceWith(
        "/bff/login?returnUrl=%2Fcases%3Fstatus%3Dactive%26patientRef%3DPT-9000",
      );
    });
    expect(await screen.findByRole("status")).toHaveTextContent(
      "Redirecting you to sign in…",
    );
    // The page itself never rendered.
    expect(
      screen.queryByRole("heading", { level: 1, name: "Cases" }),
    ).not.toBeInTheDocument();
  });

  it("does not start a sign-in when a route is only preloaded", async () => {
    const assign = stubLocationAssign();
    const { router } = renderRoute("/");
    await screen.findByRole("heading", { name: "You are not signed in" });

    await router.preloadRoute({ to: "/audit" });

    expect(assign).not.toHaveBeenCalled();
  });

  it("shows the 403 page, inside the shell, to a user without the permission", async () => {
    const { router, container } = renderRoute("/cases?status=closed", {
      user: demoPersonas.ava,
    });

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "You do not have access to this page",
      }),
    ).toBeVisible();
    expect(screen.getByText(/Your role does not include Cases/)).toBeVisible();
    // The address stays, and the navigation is still there, without the forbidden screen.
    expect(router.state.location.href).toBe("/cases?status=closed");
    const nav = screen.getByRole("navigation", { name: "Main" });
    expect(
      within(nav).queryByRole("link", { name: "Cases" }),
    ).not.toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("renders the screen for a user with the permission", async () => {
    renderRoute("/cases", { user: demoPersonas.drLee });

    expect(await screenHeading("Cases")).toBeVisible();
  });

  const personas: [string, CurrentUser][] = [
    ["Cora", demoPersonas.cora],
    ["Dr. Lee", demoPersonas.drLee],
    ["Omar", demoPersonas.omar],
    ["Ava", demoPersonas.ava],
  ];
  const guardedScreens = navigation.filter((item) => item.href !== "/");

  describe.each(personas)("for %s", (_name, persona) => {
    it.each(guardedScreens.map((item) => [item.href, item] as const))(
      "%s opens exactly when the navigation offers it",
      async (href, item) => {
        renderRoute(href, { user: persona });

        const allowed =
          item.permission === null || hasPermission(persona, item.permission);
        if (allowed) {
          expect(await screenHeading(item.label)).toBeVisible();
        } else {
          expect(
            await screenHeading("You do not have access to this page"),
          ).toBeVisible();
          expect(
            screen.getByText(
              new RegExp(`Your role does not include ${item.label}`),
            ),
          ).toBeVisible();
        }
      },
    );
  });
});
