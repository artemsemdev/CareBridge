import {
  daysAgo,
  milestoneByCode,
  openCase,
  waitForMilestoneStatus,
} from "../../support/care-management.ts";
import { environment } from "../../support/environment.ts";
import { expect, test } from "../../support/fixtures.ts";
import { waitForAlerts } from "../../support/monitoring.ts";
import { AlertsPage } from "../../support/pages/alerts-page.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";
import { TasksPage } from "../../support/pages/tasks-page.ts";
import { TimelineTab } from "../../support/pages/timeline-tab.ts";

// Journey 3 of #90: missed milestone → task → milestone satisfied, the late-completion loop of #79 across four
// contexts. Care Management's milestone scheduler marks a due milestone Missed once it is past its grace period (2 days)
// and publishes milestone-missed; Monitoring raises a High missed-milestone alert; Coordination turns it into a
// "Follow up on missed milestone" task that carries the milestone; Cora completes the task in the work queue, and its
// task-completed makes Care Management complete the milestone late (Missed → Completed). Insights keeps both facts on
// the case's timeline.
//
// Nothing is faked: the case is discharged five days ago, so its 48-hour call fell due three days ago and is past the
// grace period. The scheduler runs every 15 minutes by default; the global setup runs the AppHost with a 5-second
// interval (support/apphost.ts), so the milestone is missed seconds after the intake. Against E2E_BASE_URL the
// environment's own interval applies, and the journey is skipped.
//
// Not @smoke: it waits for asynchronous work in four contexts and needs the setup project's saved session.

const missedCode = "follow-up-call-48h";
const alertTitle = `Missed care-plan milestone: ${missedCode}`;
const taskTitle = "Follow up on missed milestone";

test.describe("journey 3: missed milestone to a satisfied milestone", () => {
  test.use({ persona: "cora" });

  test("a milestone missed past its grace period becomes a task, and completing the task completes the milestone", async ({
    page,
    seed,
    axe,
  }) => {
    test.skip(
      !environment.managesAppHost,
      "Needs the AppHost the global setup starts, whose milestone scheduler runs every 5 seconds (support/apphost.ts).",
    );
    // The scheduler, the alert, the task, the late completion and Insights all work asynchronously.
    test.slow();
    const opened = await openCase(seed, { dischargeDate: daysAgo(5) });
    const call = milestoneByCode(opened, missedCode);
    const detail = new CaseDetailPage(page, axe);
    const alerts = new AlertsPage(page, axe);
    const tasks = new TasksPage(page, axe);
    const timeline = new TimelineTab(page, axe);

    await test.step("the scheduler marks the 48-hour call missed, and the Care plan tab says so", async () => {
      // First through the API: a failure here is the scheduler's, not the page's.
      await waitForMilestoneStatus(seed, opened.id, call.id, "missed");
      await page.goto(`/cases/${opened.id}?tab=care-plan`);
      await detail.expectCarePlan(opened.id);
      await detail.expectMilestone(call.title, "Missed");
    });

    await test.step("Monitoring raises a High alert for the missed milestone", async () => {
      const [alert] = await waitForAlerts(seed, opened.id, 1);
      expect(alert).toMatchObject({ title: alertTitle, severity: "high" });
      await alerts.gotoCase(opened.id);
      await alerts.expectTitles([alertTitle]);
      await alerts.expectStatus(alertTitle, "Open");
    });

    await test.step("Coordination's follow-up task waits in the queue, and Cora starts and completes it", async () => {
      await tasks.gotoCase(opened.id, "unassigned");
      await tasks.expectInColumn(taskTitle, "Open");
      await tasks.act(taskTitle, "Start", "Task started");
      await tasks.openView("Assigned to me");
      await tasks.expectInColumn(taskTitle, "In progress");
      await tasks.act(taskTitle, "Complete", "Task completed");
      await expect(tasks.card(taskTitle)).toHaveCount(0);
    });

    await test.step("the task's completion satisfies the milestone, completed late by the task", async () => {
      await waitForMilestoneStatus(seed, opened.id, call.id, "completed");
      await page.goto(`/cases/${opened.id}?tab=care-plan`);
      await detail.expectCarePlan(opened.id);
      await detail.expectMilestone(call.title, "Completed");
    });

    await test.step("the case's timeline keeps both facts: missed, then completed by the task", async () => {
      await timeline.goto(opened.id);
      await timeline.waitForEntry(
        `Milestone ${missedCode} missed, due on ${call.dueDate}`,
      );
      await timeline.waitForEntry("High missed-milestone alert raised");
      await timeline.waitForEntry(/Task missed-milestone-follow-up created/);
      await timeline.waitForEntry(
        `Milestone ${missedCode} completed (by a task)`,
      );
    });
  });
});
