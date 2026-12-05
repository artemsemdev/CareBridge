import { screen, waitFor, within } from "@testing-library/react";
import { http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  buildTask,
  coraSubject,
  manyTasks,
  sampleTasks,
  taskFixtureCaseId,
  taskFixtureNow,
  taskId,
} from "@/features/coordination/testing/task-fixtures";
import { TaskApiFake } from "@/features/coordination/testing/task-handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The work queue (/tasks, #82) through the app's router, against a fake of the task API with its own copy of the
// filters, order and paging (testing/task-handlers.ts): the views and filters in the address, the board and the list,
// paging, and who sees what. Changing a task is in TaskActions.test.tsx.

function serve(fake = new TaskApiFake(sampleTasks)) {
  server.use(...fake.handlers());
  return fake;
}

async function renderQueue(
  path = "/tasks",
  user: CurrentUser = demoPersonas.cora,
) {
  const result = renderRoute(path, { user });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "heading",
    { level: 1, name: "Tasks" },
    { timeout: 5_000 },
  );
  return result;
}

/** The ids of the tasks shown, on the board or in the list, in the screen's order. */
async function shownTasks(): Promise<string[]> {
  await waitFor(() => {
    expect(
      document.querySelectorAll("[data-task-id]").length +
        screen.queryAllByText(/^No tasks|^Nothing |^No unassigned|^No overdue/)
          .length,
    ).toBeGreaterThan(0);
  });
  return [...document.querySelectorAll<HTMLElement>("[data-task-id]")].map(
    (element) => element.dataset.taskId ?? "",
  );
}

function column(name: string): HTMLElement {
  return screen.getByRole("region", { name: new RegExp(`^${name} \\(`) });
}

function viewLink(name: string): HTMLElement {
  return within(
    screen.getByRole("navigation", { name: "Task views" }),
  ).getByRole("link", { name });
}

describe("the work queue", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(taskFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("opens on the user's own tasks, on a board with a column per active status", async () => {
    const fake = serve();
    await renderQueue();

    await screen.findByRole("region", { name: "Open (1)" });
    expect(column("Open")).toHaveAttribute("data-status", "open");
    expect(
      within(column("In progress")).getByRole("heading", {
        level: 3,
        name: "Review Critical threshold alert: threshold.oxygen-saturation",
      }),
    ).toBeVisible();
    expect(screen.getByRole("region", { name: "Deferred (1)" })).toBeVisible();
    expect(viewLink("Assigned to me")).toHaveAttribute("aria-current", "page");
    expect(fake.listRequests.at(-1)?.searchParams.get("assignee")).toBe("me");
    // Completed tasks are hidden unless chosen.
    expect(
      screen.queryByRole("region", { name: /^Completed/ }),
    ).not.toBeInTheDocument();
  });

  it("highlights the overdue task in words, not colour alone", async () => {
    serve();
    await renderQueue();

    const card = await screen.findByRole("article", {
      name: "Review Critical threshold alert: threshold.oxygen-saturation",
    });
    const due = card.querySelector("[data-due]");
    expect(due).toHaveAttribute("data-due", "overdue");
    expect(due).toHaveTextContent("Overdue by 30 min");
    expect(due?.closest("[aria-live]")).toBeNull();
  });

  it.each([
    ["Due soon", "dueSoon", [taskId(2)]],
    ["Overdue", "overdue", [taskId(1)]],
    ["Unassigned", "unassigned", [taskId(3)]],
    ["Everyone", "team", sampleTasks.map((task) => task.id)],
  ])(
    "switches to the %s view in the address",
    async (label, view, expected) => {
      serve();
      const { router, user } = await renderQueue();
      await screen.findByRole("region", { name: "Open (1)" });

      await user.click(viewLink(label));

      await waitFor(() => {
        expect(router.state.location.search).toEqual({ view });
      });
      expect(viewLink(label)).toHaveAttribute("aria-current", "page");
      await waitFor(async () => {
        expect((await shownTasks()).sort()).toEqual([...expected].sort());
      });
    },
  );

  it("asks the API for the tasks due within 4 hours that are not overdue", async () => {
    const fake = serve();
    await renderQueue("/tasks?view=dueSoon");
    await screen.findByRole("region", { name: "Open (1)" });

    const query = fake.listRequests.at(-1)?.searchParams;
    expect(query?.get("overdue")).toBe("false");
    expect(query?.get("dueBefore")).toBe("2026-12-03T14:00:00.000Z");
    expect(query?.get("assignee")).toBeNull();
  });

  it("filters from a deep link, and clears the filters", async () => {
    serve();
    const { router, user } = await renderQueue(
      "/tasks?view=team&priority=urgent,high",
    );

    await waitFor(async () => {
      expect((await shownTasks()).sort()).toEqual([taskId(1), taskId(2)]);
    });
    const priorities = screen.getByRole("group", {
      name: "Filter by priority",
    });
    expect(
      within(priorities).getByRole("button", { name: "Urgent" }),
    ).toHaveAttribute("aria-pressed", "true");

    await user.click(screen.getByRole("button", { name: "Clear filters" }));

    await waitFor(() => {
      expect(router.state.location.search).toEqual({ view: "team" });
    });
    await waitFor(async () => {
      expect(await shownTasks()).toHaveLength(5);
    });
  });

  it("shows one case's tasks, and every case again", async () => {
    const fake = serve();
    const { router, user } = await renderQueue(
      `/tasks?view=team&caseId=${taskFixtureCaseId}`,
    );
    await screen.findByRole("region", { name: "Open (3)" });
    expect(fake.listRequests.at(-1)?.searchParams.get("caseId")).toBe(
      taskFixtureCaseId,
    );

    await user.click(
      screen.getByRole("button", { name: "One case only: show every case" }),
    );

    await waitFor(() => {
      expect(router.state.location.search).toEqual({ view: "team" });
    });
  });

  it("shows completed tasks in their own column when chosen", async () => {
    serve(
      new TaskApiFake([
        ...sampleTasks,
        {
          ...sampleTasks[1],
          id: taskId(9),
          title: "Done already",
          status: "completed",
        } as (typeof sampleTasks)[number],
      ]),
    );
    const { user } = await renderQueue("/tasks?view=team");
    await screen.findByRole("region", { name: "Open (3)" });

    await user.click(
      within(screen.getByRole("group", { name: "Filter by status" })).getByRole(
        "button",
        { name: "Completed" },
      ),
    );

    expect(
      await screen.findByRole("region", { name: "Completed (1)" }),
    ).toBeVisible();
  });

  it("switches to the list in the address, pages with Load more, and back to the board", async () => {
    serve(new TaskApiFake(manyTasks(30)));
    const { router, user } = await renderQueue("/tasks?view=team");
    await screen.findByRole("region", { name: "Open (25+)" });

    await user.click(screen.getByRole("button", { name: "List" }));

    await waitFor(() => {
      expect(router.state.location.search).toEqual({
        view: "team",
        layout: "list",
      });
    });
    const table = await screen.findByRole("table", {
      name: /^Tasks, earliest due first/,
    });
    expect(within(table).getAllByRole("row")).toHaveLength(26);
    expect(screen.getByText("Showing the first 25 tasks.")).toBeVisible();

    await user.click(screen.getByRole("button", { name: "Load more" }));

    expect(await screen.findByText("Showing all 30 tasks.")).toBeVisible();
    expect(within(table).getAllByRole("row")).toHaveLength(31);
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Board" }));
    await waitFor(() => {
      expect(router.state.location.search).toEqual({ view: "team" });
    });
  });

  it("reads each column of the board on its own, so a full column hides no other status (#305)", async () => {
    // 30 open tasks due first fill the first page of the whole queue: the task in progress, due last, is on page 2.
    const fake = serve(
      new TaskApiFake([
        ...manyTasks(30),
        buildTask(31, {
          status: "inProgress",
          title: "Started, due last",
          dueInMinutes: 600,
          assigneeId: coraSubject,
          startedAt: "2026-12-03T09:00:00.000Z",
        }),
      ]),
    );
    const { user } = await renderQueue("/tasks?view=team");

    const inProgress = await screen.findByRole("region", {
      name: "In progress (1)",
    });
    expect(
      within(inProgress).getByRole("heading", {
        level: 3,
        name: "Started, due last",
      }),
    ).toBeVisible();
    expect(screen.getByRole("region", { name: "Deferred (0)" })).toBeVisible();
    // Each column asks for its own status.
    expect(
      fake.listRequests.map((url) => url.searchParams.getAll("status")).sort(),
    ).toEqual([["deferred"], ["inProgress"], ["open"]]);

    // The open column has more than a page: its count says so, and its own "Load more" reads the rest.
    const open = screen.getByRole("region", { name: "Open (25+)" });
    expect(within(open).getAllByRole("article")).toHaveLength(25);
    expect(
      within(inProgress).queryByRole("button", { name: /^Load more/ }),
    ).not.toBeInTheDocument();
    await user.click(
      within(open).getByRole("button", { name: "Load more: Open" }),
    );

    expect(
      await screen.findByRole("region", { name: "Open (30)" }),
    ).toBeVisible();
    expect(within(column("Open")).getAllByRole("article")).toHaveLength(30);
    expect(
      within(column("Open")).queryByRole("button", { name: /^Load more/ }),
    ).not.toBeInTheDocument();
    expect(screen.getByText("Showing all 31 tasks.")).toBeVisible();
  });

  it("says when a view is empty", async () => {
    serve(new TaskApiFake([]));
    await renderQueue();

    expect(
      await screen.findByRole("heading", { name: "Nothing assigned to you" }),
    ).toBeVisible();
  });

  it("shows the API's problem and tries again", async () => {
    serve();
    let fail = true;
    server.use(
      http.get("/api/coordination/v1/tasks", () =>
        fail
          ? problemResponse(503, { title: "Service Unavailable" })
          : undefined,
      ),
    );
    const { user } = await renderQueue();

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Something went wrong",
    );
    fail = false;
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(
      await screen.findByRole("region", { name: "Open (1)" }),
    ).toBeVisible();
  });

  it("has no axe violations on the board and on the list", async () => {
    serve();
    const { container, user } = await renderQueue("/tasks?view=team");
    await screen.findByRole("region", { name: "Open (3)" });
    expect(await axe(container)).toHaveNoViolations();

    await user.click(screen.getByRole("button", { name: "List" }));
    await screen.findByRole("table", { name: /^Tasks, earliest due first/ });
    expect(await axe(container)).toHaveNoViolations();
  });
});

describe("who sees what in the work queue", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(taskFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("offers Cora the lifecycle actions and Assign to me", async () => {
    serve();
    await renderQueue("/tasks?view=team");
    await screen.findByRole("region", { name: "Open (3)" });

    expect(
      screen.getByRole("button", {
        name: "Complete: Review Critical threshold alert: threshold.oxygen-saturation",
      }),
    ).toBeVisible();
    expect(
      screen.getByRole("button", {
        name: "Start: Follow up on missed milestone",
      }),
    ).toBeVisible();
    expect(
      screen.getByRole("button", {
        name: "Assign to me: Follow up on missed milestone",
      }),
    ).toBeVisible();
  });

  it("lets Omar assign but not start or complete", async () => {
    serve(new TaskApiFake(sampleTasks, demoPersonas.omar.sub));
    await renderQueue("/tasks?view=team", demoPersonas.omar);
    await screen.findByRole("region", { name: "Open (3)" });

    expect(
      screen.getByRole("button", {
        name: "Assign to me: Follow up on missed milestone",
      }),
    ).toBeVisible();
    expect(
      screen.queryByRole("button", { name: /^(Start|Complete|Reopen):/ }),
    ).not.toBeInTheDocument();
  });

  it("shows Dr. Lee the queue read-only", async () => {
    serve();
    await renderQueue("/tasks?view=team", demoPersonas.drLee);
    await screen.findByRole("region", { name: "Open (3)" });

    expect(
      screen.queryByRole("button", {
        name: /^(Start|Complete|Reopen|Assign to me):/,
      }),
    ).not.toBeInTheDocument();
  });

  it("is not open to Ava, who has no tasks", async () => {
    const fake = serve();
    renderRoute("/tasks", { user: demoPersonas.ava });

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "You do not have access to this page",
      }),
    ).toBeVisible();
    expect(fake.listRequests).toHaveLength(0);
  });
});
