import { screen, waitFor, within } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { ForbiddenError, SignInRequiredError } from "@/app/routing/guards";
import { pageTitle } from "@/app/routing/page-title";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { stubLocationAssign } from "@/shared/testing/browser-apis";
import { renderRoute } from "@/test/router";

// WCAG 2.4.2 (page titled) and the announcement of a client-side navigation (#94, docs/accessibility.md).

afterEach(() => {
  document.title = "";
});

function announcer(): HTMLElement {
  const element = document.querySelector<HTMLElement>(
    "[data-slot=route-announcer]",
  );
  if (element === null) {
    throw new Error("The route announcer is not rendered.");
  }
  return element;
}

describe("pageTitle", () => {
  it("names the page first, then where it sits, then the app", () => {
    expect(
      pageTitle({
        breadcrumbs: ["Cases", "Case"],
        notFound: false,
        error: undefined,
      }),
    ).toBe("Case · Cases · CareBridge");
  });

  it("names the 404, 403, sign-in and error pages instead of the screen they replace", () => {
    const base = { breadcrumbs: ["Audit log"], notFound: false };
    expect(pageTitle({ ...base, notFound: true, error: undefined })).toBe(
      "Page not found · CareBridge",
    );
    expect(pageTitle({ ...base, error: new ForbiddenError("Audit log") })).toBe(
      "Access denied · CareBridge",
    );
    expect(pageTitle({ ...base, error: new SignInRequiredError() })).toBe(
      "Signing in · CareBridge",
    );
    expect(pageTitle({ ...base, error: new Error("boom") })).toBe(
      "Something went wrong · CareBridge",
    );
  });
});

describe("the document title and the route announcer", () => {
  it("titles each screen, and announces a navigation but not the first page", async () => {
    const { user } = renderRoute("/", { user: demoPersonas.cora });
    await screen.findByRole("heading", { level: 1, name: "Welcome, Cora" });

    await waitFor(() => {
      expect(document.title).toBe("Home · CareBridge");
    });
    expect(announcer()).toHaveAttribute("aria-live", "polite");
    expect(announcer()).toBeEmptyDOMElement();

    await user.click(
      within(screen.getByRole("navigation", { name: "Main" })).getByRole(
        "link",
        { name: "Appointments" },
      ),
    );

    await waitFor(() => {
      expect(document.title).toBe("Appointments · CareBridge");
    });
    expect(announcer()).toHaveTextContent("Appointments · CareBridge");
  });

  it("titles the 404 page", async () => {
    renderRoute("/no/such/page", { user: demoPersonas.cora });
    await screen.findByRole("heading", { level: 1, name: "Page not found" });

    await waitFor(() => {
      expect(document.title).toBe("Page not found · CareBridge");
    });
  });

  it("titles the 403 page", async () => {
    renderRoute("/cases", { user: demoPersonas.ava });
    await screen.findByRole("heading", {
      level: 1,
      name: "You do not have access to this page",
    });

    await waitFor(() => {
      expect(document.title).toBe("Access denied · CareBridge");
    });
  });

  it("titles the sign-in redirect", async () => {
    stubLocationAssign();
    renderRoute("/cases");
    await screen.findByText("Redirecting you to sign in…");

    await waitFor(() => {
      expect(document.title).toBe("Signing in · CareBridge");
    });
  });
});
