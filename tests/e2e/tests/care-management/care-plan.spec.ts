import { firstMilestone, openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";

// A milestone change through the whole system (#67): the SPA reads the care plan with its ETag and sends it back in
// If-Match through the BFF, Care Management completes the milestone over that version, and the page shows the answer
// at once and after a reload. The case is seeded through the API as Cora (support/care-management.ts), so the test
// starts on the case page; the intake form has its own test (journeys/intake-to-plan-activated.spec.ts).
//
// Not @smoke: it needs the saved session of the setup project, which `pnpm test:smoke` skips, and the smoke tests
// already cover the case page through the BFF. It runs in the full suite (`pnpm test`, e2e-full.yml).
test.describe("the care plan", () => {
  test.use({ persona: "cora" });

  test("a coordinator completes a milestone and the case shows it", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const { id: milestoneId, title } = firstMilestone(opened);
    const total = opened.carePlan.milestones.length;
    const detail = new CaseDetailPage(page, axe);

    await page.goto(`/cases/${opened.id}`);
    await detail.expectCase(opened.id, opened.patientRef, {
      templateCode: "heart-failure",
      status: "Active",
    });
    await detail.openTab("Care plan");
    await detail.expectCarePlan(opened.id);
    // Discharged yesterday, so the first milestone is not due yet.
    await detail.expectMilestone(title, "Upcoming");

    const completed = page.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        response.url().endsWith(`/milestones/${milestoneId}:complete`),
    );
    await detail.completeMilestone(title);
    const response = await completed;

    expect(response.status()).toBe(200);
    // The If-Match the SPA sent is the ETag it read; the answer carries the plan's next version.
    const ifMatch = await response.request().headerValue("if-match");
    expect(ifMatch).toMatch(/^"[^"]+"$/);
    expect(response.headers().etag).toMatch(/^"[^"]+"$/);
    expect(response.headers().etag).not.toBe(ifMatch);
    await detail.expectMilestone(title, "Completed");
    await expect(detail.progress).toHaveAttribute(
      "aria-valuetext",
      `1 of ${String(total)} milestones resolved`,
    );

    // The change is stored: a reload reads it back, on the same tab.
    await page.reload();
    await detail.expectCarePlan(opened.id);
    await detail.expectMilestone(title, "Completed");

    // The Overview agrees: the case's own summary of the plan has the change.
    await detail.openTab("Overview");
    await expect(detail.progress).toHaveAttribute(
      "aria-valuetext",
      `1 of ${String(total)} milestones resolved`,
    );
    await axe.check(page);
  });
});
