import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";

// A case status change through the whole system (#210): the SPA reads the case with its ETag and sends it back in
// If-Match through the BFF, Care Management closes the case and cancels its care plan in one transaction, and the page
// shows both at once and after a reload. The case is seeded through the API as Cora (support/care-management.ts), so
// the test starts on the case page.
//
// Not @smoke: it needs the saved session of the setup project, which `pnpm test:smoke` skips, and the smoke tests
// already cover the case page through the BFF. It runs in the full suite (`pnpm test`, e2e-full.yml).
test.describe("the case status", () => {
  test.use({ persona: "cora" });

  test("a coordinator closes a case and its care plan is canceled", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const detail = new CaseDetailPage(page, axe);

    await page.goto(`/cases/${opened.id}`);
    await detail.expectCase(opened.id, opened.patientRef, {
      templateCode: "heart-failure",
      status: "Active",
    });
    await detail.expectStatus("Active");

    const transitioned = page.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        response.url().endsWith(`/cases/${opened.id}:transition`),
    );
    await detail.closeCase("Goals met");
    const response = await transitioned;

    expect(response.status()).toBe(200);
    expect(response.request().postDataJSON()).toEqual({
      action: "close",
      outcome: "goalsMet",
    });
    // The If-Match the SPA sent is the ETag it read; the answer carries the case's next version.
    const ifMatch = await response.request().headerValue("if-match");
    expect(ifMatch).toMatch(/^"[^"]+"$/);
    expect(response.headers().etag).toMatch(/^"[^"]+"$/);
    expect(response.headers().etag).not.toBe(ifMatch);
    await detail.expectStatus("Closed");
    await expect(detail.planProgress).toContainText("Canceled plan");
    await expect(detail.statusActions).toContainText(
      "This case is closed, so its status no longer changes.",
    );
    await expect(detail.statusActions.getByRole("button")).toHaveCount(0);

    // The change is stored: a reload reads it back.
    await page.reload();
    await detail.expectStatus("Closed");
    await expect(detail.keyDates).toContainText("OutcomeGoals met");
    await expect(detail.planProgress).toContainText("Canceled plan");

    // The Care plan tab agrees: the plan was canceled with the case, so no milestone changes any more.
    await detail.openTab("Care plan");
    await detail.expectCarePlan(opened.id);
    await expect(detail.carePlan).toContainText(
      "The plan was canceled, so its milestones no longer change. Reason: The case was closed.",
    );
    await expect(detail.milestones.getByRole("button")).toHaveCount(0);
  });
});
