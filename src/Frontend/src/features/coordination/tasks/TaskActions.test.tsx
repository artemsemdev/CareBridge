import { act, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  buildTask,
  coraSubject,
  omarSubject,
  sampleTasks,
  taskFixtureNow,
  taskId,
} from "@/features/coordination/testing/task-fixtures";
import { TaskApiFake } from "@/features/coordination/testing/task-handlers";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { createdLiveConnections } from "@/shared/live/testing/fake-live-connection";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// Changing tasks in the work queue (/tasks, #82) through the app's router, against the task API fake with its own
// state machine, assignment rules and ETags: the card and drawer actions, the drawer's deep link, assignment, a
// colleague's change in between (412, 409), the sidebar counter and the live refresh.

function serve(fake = new TaskApiFake(sampleTasks)) {
  server.use(...fake.handlers());
  return fake;
}

async function renderQueue(
  path = "/tasks?view=team",
  user: CurrentUser = demoPersonas.cora,
) {
  const result = renderRoute(path, { user });
  // An open drawer hides the page from assistive technology (a modal sheet): look past that.
  await screen.findByRole(
    "heading",
    { level: 1, name: "Tasks", hidden: true },
    { timeout: 5_000 },
  );
  return result;
}

function card(id: string): HTMLElement {
  const found = document.querySelector<HTMLElement>(
    `article[data-task-id="${id}"]`,
  );
  if (found === null) {
    throw new Error(`No card for task ${id}`);
  }
  return found;
}

async function drawer(name: string) {
  return screen.findByRole("dialog", { name });
}

const missedMilestone = "Follow up on missed milestone";
const urgentTitle =
  "Review Critical threshold alert: threshold.oxygen-saturation";

describe("changing a task", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(taskFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("starts an unassigned task from its card, which assigns it to the user", async () => {
    const fake = serve();
    const { user } = await renderQueue();
    await screen.findByRole("region", { name: "Open (3)" });

    await user.click(
      screen.getByRole("button", { name: `Start: ${missedMilestone}` }),
    );

    await screen.findByRole("region", { name: "In progress (2)" });
    expect(fake.calls).toEqual([
      { id: taskId(3), action: "start", ifMatch: '"1"', body: undefined },
    ]);
    expect(fake.get(taskId(3))?.assigneeId).toBe(coraSubject);
    expect(within(card(taskId(3))).getByText("You")).toBeVisible();
  });

  it("completes a task from its card, and the board no longer shows it", async () => {
    const fake = serve();
    const { user } = await renderQueue();
    await screen.findByRole("region", { name: "In progress (1)" });

    await user.click(
      screen.getByRole("button", { name: `Complete: ${urgentTitle}` }),
    );

    await screen.findByRole("region", { name: "In progress (0)" });
    expect(fake.get(taskId(1))?.status).toBe("completed");
  });

  it("opens the drawer from a deep link, with the task's details, links and history", async () => {
    serve();
    const { container } = await renderQueue(`/tasks?task=${taskId(1)}`);

    const sheet = await drawer(urgentTitle);
    expect(sheet).toHaveAccessibleDescription(
      "Alert follow-up · Urgent priority",
    );
    expect(
      await within(sheet).findByRole("link", {
        name: "View the alert in the alert queue",
      }),
    ).toHaveAttribute(
      "href",
      expect.stringMatching(
        /^\/alerts\?caseId=.+&status=open%2Cacknowledged%2Cresolved$/,
      ),
    );
    expect(
      within(sheet).getByRole("link", { name: "Open the case" }),
    ).toBeVisible();
    const history = within(sheet).getByRole("region", { name: "History" });
    expect(history).toHaveTextContent("Created");
    expect(history).toHaveTextContent("Started");
    expect(within(sheet).getByText("Assignee").nextSibling).toHaveTextContent(
      "You",
    );
    expect(await axe(container)).toHaveNoViolations();
  });

  it("links a missed-milestone task to the case's care plan", async () => {
    serve();
    await renderQueue(`/tasks?view=team&task=${taskId(3)}`);

    const sheet = await drawer(missedMilestone);
    expect(
      await within(sheet).findByRole("link", {
        name: "View the milestone on the care plan",
      }),
    ).toHaveAttribute("href", expect.stringContaining("tab=care-plan"));
  });

  it("opens from a card's title and closes back to it, in the address", async () => {
    serve();
    const { router, user } = await renderQueue();
    await screen.findByRole("region", { name: "Open (3)" });

    await user.click(screen.getByRole("link", { name: missedMilestone }));

    await drawer(missedMilestone);
    expect(router.state.location.search).toEqual({
      view: "team",
      task: taskId(3),
    });

    await user.keyboard("{Escape}");

    await waitFor(() => {
      expect(router.state.location.search).toEqual({ view: "team" });
    });
    await waitFor(() => {
      expect(screen.getByRole("link", { name: missedMilestone })).toHaveFocus();
    });
  });

  it("defers and reopens a task in the drawer with its version", async () => {
    const fake = serve();
    const { user } = await renderQueue(`/tasks?task=${taskId(2)}`);
    const sheet = await drawer(sampleTasks[1]?.title ?? "");

    await user.click(
      await within(sheet).findByRole("button", { name: /^Defer:/ }),
    );

    await waitFor(() => {
      expect(fake.get(taskId(2))?.status).toBe("deferred");
    });
    await user.click(
      await within(sheet).findByRole("button", { name: /^Reopen:/ }),
    );
    await waitFor(() => {
      expect(fake.get(taskId(2))?.status).toBe("open");
    });
    expect(fake.calls.map((call) => [call.action, call.ifMatch])).toEqual([
      ["defer", '"1"'],
      ["reopen", '"2"'],
    ]);
  });

  it("explains in the drawer why a task assigned to someone else cannot be started", async () => {
    serve();
    await renderQueue(`/tasks?view=team&task=${taskId(5)}`);

    const sheet = await drawer("Call the patient about the weight log");
    expect(
      await within(sheet).findByText(
        "It is assigned to someone else: reassign it before starting it.",
      ),
    ).toBeVisible();
    expect(
      within(sheet).queryByRole("button", { name: /^Start:/ }),
    ).not.toBeInTheDocument();
    expect(within(sheet).getByText("What to do")).toBeVisible();
  });

  it("assigns a task to someone else, checking the user ID first", async () => {
    const fake = serve();
    const { user } = await renderQueue(`/tasks?view=team&task=${taskId(3)}`);
    const sheet = await drawer(missedMilestone);

    await user.click(
      await within(sheet).findByRole("button", {
        name: "Assign to someone else",
      }),
    );
    const dialog = await screen.findByRole("dialog", { name: "Assign task" });
    await user.click(
      within(dialog).getByRole("button", { name: "Assign task" }),
    );
    expect(
      within(dialog).getByLabelText("User ID"),
    ).toHaveAccessibleDescription(
      /^Enter the user ID of the person who gets the task\./,
    );

    await user.type(within(dialog).getByLabelText("User ID"), omarSubject);
    await user.click(
      within(dialog).getByRole("button", { name: "Assign task" }),
    );

    await waitFor(() => {
      expect(fake.get(taskId(3))?.assigneeId).toBe(omarSubject);
    });
    expect(fake.calls.at(-1)).toEqual({
      id: taskId(3),
      action: "assign",
      ifMatch: '"1"',
      body: { assigneeId: omarSubject },
    });
    await waitFor(() => {
      expect(
        screen.queryByRole("dialog", { name: "Assign task" }),
      ).not.toBeInTheDocument();
    });
  });

  it("says so and refreshes when the task changed elsewhere (412), then retries with the new version", async () => {
    const fake = serve();
    const { user } = await renderQueue();
    await screen.findByRole("region", { name: "Open (3)" });
    fake.changeElsewhere(taskId(3), { description: "Changed elsewhere." });

    await user.click(
      screen.getByRole("button", { name: `Start: ${missedMilestone}` }),
    );

    expect(await screen.findByText("The task changed")).toBeVisible();
    expect(
      screen.getByText(new RegExp(`Someone changed "${missedMilestone}"`)),
    ).toBeVisible();
    expect(fake.get(taskId(3))?.status).toBe("open");

    await user.click(
      screen.getByRole("button", { name: `Start: ${missedMilestone}` }),
    );
    await waitFor(() => {
      expect(fake.get(taskId(3))?.status).toBe("inProgress");
    });
    expect(fake.calls.at(-1)?.ifMatch).toBe('"2"');
  });

  it("says so clearly when the change is no longer allowed (409)", async () => {
    const fake = serve();
    const { user } = await renderQueue();
    await screen.findByRole("region", { name: "Open (3)" });
    // Canceled elsewhere with the version the queue holds, so only the status refuses the start.
    const task = fake.get(taskId(3));
    if (task !== undefined) {
      task.status = "canceled";
    }

    await user.click(
      screen.getByRole("button", { name: `Start: ${missedMilestone}` }),
    );

    expect(await screen.findByText("The change was not allowed")).toBeVisible();
    expect(
      screen.getByText(/is canceled; start is not allowed in that status\./),
    ).toBeVisible();
    await waitFor(() => {
      expect(
        document.querySelector(`[data-task-id="${taskId(3)}"]`),
      ).toBeNull();
    });
  });

  it("says when a deep-linked task does not exist", async () => {
    serve();
    await renderQueue(`/tasks?task=${taskId(99)}`);

    const sheet = await drawer("Task");
    expect(await within(sheet).findByText("Task not found")).toBeVisible();
  });
});

describe("the sidebar's Tasks counter and the live refresh", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(taskFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  function tasksLink() {
    return within(screen.getByRole("navigation", { name: "Main" })).getByRole(
      "link",
      { name: /^Tasks/ },
    );
  }

  it("counts the user's active tasks, the overdue ones first", async () => {
    const fake = serve();
    renderRoute("/", { user: demoPersonas.cora });

    await waitFor(() => {
      expect(tasksLink()).toHaveTextContent(
        "Tasks (3 active, 1 overdue, 1 due soon)",
      );
    });
    expect(fake.summaryRequests).toBeGreaterThan(0);
  });

  it("works an alert's task from the queue to done, refreshed by the live push", async () => {
    const fake = serve(new TaskApiFake([]));
    const { user } = await renderQueue("/tasks?view=unassigned");
    expect(
      await screen.findByRole("heading", { name: "No unassigned tasks" }),
    ).toBeVisible();
    const [connection] = createdLiveConnections;
    await act(async () => {
      connection?.connect();
      await Promise.resolve();
    });

    // Monitoring raises an alert; coordination creates its task and the hub pushes the change.
    const raised = buildTask(7, { priority: "urgent", openedMinutesAgo: 1 });
    fake.add(raised);
    act(() => {
      connection?.emit("taskChanged", {
        change: "created",
        taskId: raised.id,
        caseId: raised.caseId,
        priority: "urgent",
        status: "open",
      });
    });

    await screen.findByRole("region", { name: "Open (1)" });
    await user.click(
      screen.getByRole("button", { name: `Start: ${raised.title}` }),
    );
    // Starting it made it the user's own: the counter follows.
    await waitFor(() => {
      expect(tasksLink()).toHaveTextContent("Tasks (1 active, 1 due soon)");
    });
    await user.click(screen.getByRole("link", { name: "Assigned to me" }));
    await user.click(
      await screen.findByRole("button", { name: `Complete: ${raised.title}` }),
    );

    await waitFor(() => {
      expect(fake.get(raised.id)?.status).toBe("completed");
    });
    expect(
      await screen.findByRole("heading", { name: "Nothing assigned to you" }),
    ).toBeVisible();
  });
});
