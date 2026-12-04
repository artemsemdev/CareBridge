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

  // The legacy tasks page went at the coordination cutover (#83); the dashboard is served by the reporting service,
  // which is still legacy.
  test("loads under /legacy/ and shows the dashboard through the BFF", async ({
    page,
    axe,
  }) => {
    const summary = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === "/api/dashboard/summary" &&
        response.request().method() === "GET",
    );
    await page.goto("/legacy/");

    expect((await summary).status()).toBe(200);
    await expect(
      page.getByRole("heading", { level: 1, name: "Operational Dashboard" }),
    ).toBeVisible();
    await expect(page).toHaveURL((url) => url.pathname === "/legacy/");
    // The legacy SPA is frozen until it is deleted, so its violations are reported, not enforced.
    await axe.check(page, { enforce: false });
  });

  test("sends Cases to the v2 SPA: the legacy case pages are gone (#68)", async ({
    page,
  }) => {
    await page.goto("/legacy/audit");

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
    await page.goto("/legacy/audit");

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
    await page.goto("/legacy/audit");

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

  test("sends Tasks to the v2 SPA's work queue: the legacy tasks page is gone (#83)", async ({
    page,
  }) => {
    await page.goto("/legacy/audit");

    const tasks = page
      .getByRole("navigation")
      .getByRole("link", { name: "Tasks", exact: true });
    await expect(tasks).toHaveAttribute("href", "/tasks");
    await tasks.click();

    await expect(page).toHaveURL((url) => url.pathname === "/tasks");
  });

  test("no longer reaches the legacy task and appointment APIs through the BFF (#83)", async ({
    page,
  }) => {
    await page.goto("/legacy/audit");

    // The coordination context serves tasks and appointments under /api/coordination; the BFF has no legacy route for
    // them any more. The calls run in the page, as the SPA's would.
    const statuses = await page.evaluate(async () => {
      const paths = [
        "/api/tasks",
        "/api/cases/00000000-0000-4000-8000-000000000101/tasks",
        "/api/cases/00000000-0000-4000-8000-000000000101/appointments",
      ];
      return Promise.all(
        paths.map(async (path) => {
          const response = await fetch(path, { headers: { "X-CSRF": "1" } });
          return response.status;
        }),
      );
    });

    expect(statuses).toEqual([404, 404, 404]);
  });
});
