import { openCase } from "../../support/care-management.ts";
import { waitForTasks } from "../../support/coordination.ts";
import { expect, test } from "../../support/fixtures.ts";
import { abnormalReadings, recordReading } from "../../support/monitoring.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";
import { TasksPage } from "../../support/pages/tasks-page.ts";

// The coordinator's loop through the whole system (#77, #82): an abnormal reading raises an alert in Monitoring, the
// alert-to-task policy in Coordination creates its follow-up task, and Cora works it in the work queue (/tasks) from
// unassigned to done, each change sent with the task's ETag through the BFF. Each test opens its own case and reads the
// queue filtered to it, so the tests run in parallel with any other tasks in the system.
//
// Not @smoke: it needs the saved session of the setup project, like the monitoring tests.

const taskTitle = "Review High threshold alert: threshold.heart-rate";

test.describe("the work queue as a coordinator", () => {
  test.use({ persona: "cora" });

  test("an abnormal reading's task appears in the queue, and Cora starts and completes it", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const tasks = new TasksPage(page, axe);

    await recordReading(seed, opened.id, abnormalReadings.highHeartRate);

    // The alert is raised asynchronously (ADR-014: 30 s at p95), then its task; the queue polls and takes live pushes.
    await tasks.gotoCase(opened.id, "unassigned");
    await tasks.expectInColumn(taskTitle, "Open");
    await expect(tasks.card(taskTitle)).toContainText("Unassigned");
    await axe.check(page);

    // The drawer: where the task comes from, and its history.
    await tasks.openDrawer(taskTitle);
    await expect(
      tasks.drawer.getByRole("link", {
        name: "View the alert in the alert queue",
      }),
    ).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(tasks.drawer).toBeHidden();

    // Starting it takes it: it is Cora's, in progress.
    await tasks.act(taskTitle, "Start", "Task started");
    await tasks.openView("Assigned to me");
    await tasks.expectInColumn(taskTitle, "In progress");
    await expect(tasks.card(taskTitle)).toContainText("You");

    // Completing it takes it off the active board.
    await tasks.act(taskTitle, "Complete", "Task completed");
    await expect(tasks.card(taskTitle)).toHaveCount(0);
    await tasks.main
      .getByRole("group", { name: "Filter by status" })
      .getByRole("button", { name: "Completed", exact: true })
      .click();
    await tasks.expectInColumn(taskTitle, "Completed");
    await tasks.expectLoaded();
  });

  test("the case's Tasks tab lists the case's open task and links to the queue", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    await recordReading(seed, opened.id, abnormalReadings.highHeartRate);
    const detail = new CaseDetailPage(page, axe);
    const tasks = new TasksPage(page, axe);

    // The policy creates the task after the alert; the tab then lists it (it refreshes on each live push).
    await waitForTasks(seed, opened.id, 1);
    await page.goto(`/cases/${opened.id}?tab=tasks`);
    await expect(detail.tab("Tasks")).toHaveAttribute("aria-selected", "true");
    const panel = page.getByRole("tabpanel", { name: "Tasks" });
    await expect(panel.getByRole("link", { name: taskTitle })).toBeVisible();
    await axe.check(page);

    await panel.getByRole("link", { name: taskTitle }).click();
    await expect(
      tasks.drawer.getByRole("heading", { name: taskTitle }),
    ).toBeVisible();
    await expect(page).toHaveURL(
      (url) =>
        url.pathname === "/tasks" &&
        url.searchParams.get("caseId") === opened.id,
    );
  });
});
