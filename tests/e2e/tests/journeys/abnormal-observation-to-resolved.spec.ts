import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { AlertsPage } from "../../support/pages/alerts-page.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";
import { ObservationsTab } from "../../support/pages/observations-tab.ts";
import { TasksPage } from "../../support/pages/tasks-page.ts";
import { TimelineTab } from "../../support/pages/timeline-tab.ts";

// Journey 2 of #90: abnormal observation → alert → task → resolved, across four contexts and two personas. Cora, the
// care coordinator, records a reading on her case (Monitoring); the rules raise an alert, which the case page shows
// without a reload; the alert-to-task policy creates its follow-up task (Coordination), which Cora takes and completes
// in the work queue; and Dr. Lee, the clinician, acknowledges and resolves the alert in his own browser. The case's
// timeline (Insights) then tells the whole story, the alert's notification (Notifications) included. The focused
// specs under monitoring/ and coordination/ cover each screen's details; this one walks the demo's path through them.
//
// Not @smoke: it waits for asynchronous work in several contexts and needs the setup project's saved sessions.

const alertTitle = "High heart rate";
const taskTitle = "Review High threshold alert: threshold.heart-rate";

test.describe("journey 2: abnormal observation to a resolved alert", () => {
  test.use({ persona: "cora" });

  test("Cora records an abnormal reading and works its task, and Dr. Lee resolves the alert", async ({
    page,
    seed,
    axe,
    pageAs,
  }) => {
    // The rules engine, the alert-to-task policy, the notifications and Insights all work asynchronously.
    test.slow();
    const opened = await openCase(seed);
    const detail = new CaseDetailPage(page, axe);
    const observations = new ObservationsTab(page, axe);
    const tasks = new TasksPage(page, axe);
    const timeline = new TimelineTab(page, axe);

    await test.step("Cora records an abnormal heart rate, and the alert appears on the case without a reload", async () => {
      await page.goto(`/cases/${opened.id}`);
      await detail.expectCase(opened.id, opened.patientRef, {
        templateCode: "heart-failure",
        status: "Active",
      });
      await detail.openTab("Observations");
      await observations.expectOpen(opened.id);
      await observations.expectNoAlerts();
      // Marks the document: a page load would lose the mark.
      await page.evaluate(() => {
        document.documentElement.dataset.e2eNoReload = "true";
      });

      await observations.record({ type: "Heart rate", value: "135" });
      await observations.expectRecordedToast();

      // ADR-014: 30 s at p95 from the reading to the alert.
      await expect(observations.alertItem(alertTitle)).toBeVisible({
        timeout: 45_000,
      });
      expect(
        await page.evaluate(() => document.documentElement.dataset.e2eNoReload),
      ).toBe("true");
      await axe.check(page);
    });

    await test.step("the alert's follow-up task waits in the queue, and Cora starts and completes it", async () => {
      await tasks.gotoCase(opened.id, "unassigned");
      await tasks.expectInColumn(taskTitle, "Open");
      await tasks.act(taskTitle, "Start", "Task started");
      await tasks.openView("Assigned to me");
      await tasks.expectInColumn(taskTitle, "In progress");
      await tasks.act(taskTitle, "Complete", "Task completed");
      await expect(tasks.card(taskTitle)).toHaveCount(0);
      await tasks.expectLoaded();
    });

    await test.step("Dr. Lee acknowledges and resolves the alert in his own browser", async () => {
      const drLee = await pageAs("drLee");
      const alerts = new AlertsPage(drLee, axe);
      await alerts.gotoCase(opened.id);
      await alerts.expectTitles([alertTitle]);
      await alerts.expectStatus(alertTitle, "Open");
      await alerts.acknowledge(alertTitle);
      await alerts.resolve(
        alertTitle,
        "Repeat reading 78 /min after rest; no change to the plan.",
      );
      await expect(
        alerts.main.getByRole("heading", {
          name: "No alerts match these filters",
        }),
      ).toBeVisible();
    });

    await test.step("Cora's case has no open alert, and its timeline tells the story across the contexts", async () => {
      await page.goto(`/cases/${opened.id}?tab=observations`);
      await observations.expectOpen(opened.id);
      await observations.expectNoAlerts();

      await timeline.goto(opened.id);
      // The projector's PHI-free summaries (src/Contexts/Insights, Projector.cs), one per context's event.
      await timeline.waitForEntry("Observation 8867-4 recorded");
      await timeline.waitForEntry(
        "High threshold alert raised (rule threshold.heart-rate)",
      );
      await timeline.waitForEntry(/In-app notification sent/);
      await timeline.waitForEntry(/Task moved from \w+ to Completed/);
      await timeline.waitForEntry("High alert resolved");
    });
  });
});
