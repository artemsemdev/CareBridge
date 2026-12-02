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

  test("loads under /legacy/ and lists cases through the BFF", async ({
    page,
    axe,
  }) => {
    const cases = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === "/api/cases" &&
        response.request().method() === "GET",
    );
    await page.goto("/legacy/cases");

    expect((await cases).status()).toBe(200);
    await expect(
      page.getByRole("heading", { level: 1, name: "Cases" }),
    ).toBeVisible();
    await expect(page).toHaveURL((url) => url.pathname === "/legacy/cases");
    // The legacy SPA is frozen until it is deleted, so its violations are reported, not enforced.
    await axe.check(page, { enforce: false });
  });
});
