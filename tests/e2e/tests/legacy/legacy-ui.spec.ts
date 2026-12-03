import { environment } from "../../support/environment.ts";
import { expect, test } from "../../support/fixtures.ts";

// The legacy v0.6 SPA under /legacy/ on the BFF's origin, until the frontend cutover (ADR-013): it loads, and its API
// calls reach the legacy gateway through the BFF with the persona's session. Runs only where the legacy stack does
// (E2E_LEGACY=true: the full-suite run); the pull request smoke run starts the v2 stack only.
test.describe("the legacy SPA", () => {
  test.skip(
    !environment.legacy,
    "The legacy stack is not running (E2E_LEGACY is not true).",
  );
  test.use({ persona: "omar" });

  test("loads under /legacy/ and lists tasks through the BFF", async ({
    page,
    axe,
  }) => {
    const tasks = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === "/api/tasks" &&
        response.request().method() === "GET",
    );
    await page.goto("/legacy/tasks");

    expect((await tasks).status()).toBe(200);
    await expect(
      page.getByRole("heading", { level: 1, name: "Tasks" }),
    ).toBeVisible();
    await expect(page).toHaveURL((url) => url.pathname === "/legacy/tasks");
    // The legacy SPA is frozen until it is deleted, so its violations are reported, not enforced.
    await axe.check(page, { enforce: false });
  });

  test("sends Cases to the v2 SPA: the legacy case pages are gone (#68)", async ({
    page,
  }) => {
    await page.goto("/legacy/tasks");

    const cases = page
      .getByRole("navigation")
      .getByRole("link", { name: "Cases", exact: true });
    await expect(cases).toHaveAttribute("href", "/cases");
    await cases.click();

    await expect(page).toHaveURL((url) => url.pathname === "/cases");
  });

  test("sends Alerts to the v2 SPA: the legacy alerts page is gone (#76)", async ({
    page,
  }) => {
    await page.goto("/legacy/tasks");

    const alerts = page
      .getByRole("navigation")
      .getByRole("link", { name: "Alerts", exact: true });
    await expect(alerts).toHaveAttribute("href", "/alerts");
    await alerts.click();

    await expect(page).toHaveURL((url) => url.pathname === "/alerts");
  });

  test("no longer reaches the legacy alert API through the BFF (#76)", async ({
    page,
  }) => {
    await page.goto("/legacy/tasks");

    // The monitoring context serves alerts under /api/monitoring; the BFF has no legacy route for /api/alerts. The call
    // runs in the page, as the SPA's would: the browser trusts the development certificate, Node.js does not.
    const status = await page.evaluate(async () => {
      const response = await fetch("/api/alerts", {
        headers: { "X-CSRF": "1" },
      });
      return response.status;
    });

    expect(status).toBe(404);
  });
});
