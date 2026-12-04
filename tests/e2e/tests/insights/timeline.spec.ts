import { openCase } from "../../support/care-management.ts";
import { waitForTasks } from "../../support/coordination.ts";
import { expect, test } from "../../support/fixtures.ts";
import {
  abnormalReadings,
  recordReading,
  waitForAlerts,
} from "../../support/monitoring.ts";
import { TimelineTab } from "../../support/pages/timeline-tab.ts";

// The case timeline (#88) on the running system: every context publishes its events, Insights (#86) projects them onto
// the case's timeline, and the case page's Timeline tab reads it through the BFF. An abnormal reading raises an alert,
// the alert-to-task policy creates its task, and both show on the timeline of the coordinator's own case. Insights
// consumes the events on its own subscription, so the tab is refreshed until they show.
//
// Not @smoke: it needs the saved session of the setup project.

test.describe("the case timeline", () => {
  test.use({ persona: "cora" });

  test("shows a seeded case's events, the alert and the task it created, and filters them by category", async ({
    page,
    seed,
    axe,
  }) => {
    // The rules engine, coordination and insights all work asynchronously.
    test.slow();
    const opened = await openCase(seed);
    await recordReading(seed, opened.id, abnormalReadings.highHeartRate);
    // First through the contexts' own APIs: a failure there is theirs, not the timeline's.
    const [alert] = await waitForAlerts(seed, opened.id, 1);
    expect(alert?.title).toBe("High heart rate");
    await waitForTasks(seed, opened.id, 1);

    const timeline = new TimelineTab(page, axe);
    await timeline.goto(opened.id);

    // The projector's PHI-free summaries: codes, statuses and dates (src/Contexts/Insights, Projector.cs).
    const task = await timeline.waitForEntry(/Task \S+ created, \w+ priority/);
    await expect(task).toHaveAttribute("data-category", "task");
    const raised = await timeline.waitForEntry(
      /High \w+ alert raised \(rule threshold\.heart-rate\)/,
    );
    // The severity is a word, not only a colour.
    await expect(raised).toContainText("Severity: High");
    await expect(
      timeline.entriesOf("case").filter({ hasText: "Case opened" }),
    ).toHaveCount(1);
    // Grouped by UTC day under a heading each.
    await expect(
      timeline.timeline.getByRole("heading", { level: 3 }).first(),
    ).toBeVisible();
    await axe.check(page);

    // Filtered to tasks: in the address, and only task entries.
    await timeline.filter("Tasks").click();
    await expect(timeline.filter("Tasks")).toHaveAttribute(
      "aria-pressed",
      "true",
    );
    await expect(page).toHaveURL(
      (url) => url.searchParams.get("category") === "task",
    );
    await expect(timeline.entriesOf("task")).not.toHaveCount(0);
    await expect(
      timeline.timeline.locator(
        "li[data-timeline-entry]:not([data-category='task'])",
      ),
    ).toHaveCount(0);

    // A reload keeps the filter.
    await page.reload();
    await timeline.expectOpen(opened.id);
    await expect(timeline.filter("Tasks")).toHaveAttribute(
      "aria-pressed",
      "true",
    );
    await expect(timeline.entriesOf("alert")).toHaveCount(0);
  });
});
