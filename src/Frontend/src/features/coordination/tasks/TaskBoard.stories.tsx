import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { activeTaskStatuses } from "@/features/coordination/api/tasks";
import { TaskBoard } from "@/features/coordination/tasks/TaskBoard";
import type { TaskBoardColumn } from "@/features/coordination/tasks/TaskBoard";
import { TaskQueueEmpty } from "@/features/coordination/tasks/TaskQueueParts";
import {
  coraSubject,
  sampleTasks,
  taskFixtureNow,
  taskId,
} from "@/features/coordination/testing/task-fixtures";
import type {
  CareTaskStatus,
  TaskResponse,
} from "@/shared/api/generated/coordination";
import { withFixedNow } from "../../../../.storybook/clock";
import { FailedRequest } from "../../../../.storybook/request-states";
import { waitForStory, withRouter } from "../../../../.storybook/router";

/** The board's columns for `tasks`, as the page's per-status queries give them: one per active status, all read. */
function columnsOf(
  tasks: readonly TaskResponse[],
  more: Partial<Record<CareTaskStatus, boolean>> = {},
  onLoadMore: () => void = fn(),
): TaskBoardColumn[] {
  return activeTaskStatuses.map((status) => ({
    status,
    tasks: tasks.filter((task) => task.status === status),
    hasMore: more[status] === true,
    onLoadMore,
  }));
}

const meta = {
  title: "Coordination/Work queue/Board",
  component: TaskBoard,
  decorators: [withFixedNow(taskFixtureNow), withRouter("/tasks?view=team")],
  args: {
    columns: columnsOf(sampleTasks),
    search: { view: "team" },
    abilities: { canWrite: true, canAssign: true, subject: coraSubject },
    onAction: fn(),
    onAssignToMe: fn(),
  },
} satisfies Meta<typeof TaskBoard>;

export default meta;
type Story = StoryObj<typeof meta>;

function cardOf(canvasElement: HTMLElement, id: string) {
  const card = canvasElement.querySelector<HTMLElement>(
    `article[data-task-id="${id}"]`,
  );
  if (card === null) {
    // globalThis: this module's `Error` is the Error story.
    throw new globalThis.Error(`No card for task ${id}`);
  }
  return within(card);
}

/**
 * The team's tasks as Cora sees them: a column per active status, each card with its priority, type, SLA in words
 * (an overdue one in the critical colour with an alarm clock, a due-soon one with a timer), its assignee and the actions
 * that move it on. There is no drag and drop: the buttons do it, with the keyboard as with a pointer.
 */
export const TeamBoard: Story = {
  tags: ["visual"],
  // Assertions only: the visual baseline is taken after the play function, so it must leave no focus or hover behind.
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("region", { name: "Open (3)" }),
    ).toBeVisible();
    await expect(
      canvas.getByRole("region", { name: "In progress (1)" }),
    ).toBeVisible();
    await expect(
      canvas.getByRole("region", { name: "Deferred (1)" }),
    ).toBeVisible();
    await expect(
      cardOf(canvasElement, taskId(1)).getByText("Overdue by 30 min"),
    ).toBeVisible();
    await expect(
      cardOf(canvasElement, taskId(2)).getByText("Due in 2 h"),
    ).toBeVisible();
    await expect(
      cardOf(canvasElement, taskId(5)).getByText("synthetic-persona-omar"),
    ).toBeVisible();
  },
};

/** A card's action hands the task and the action to the page, which sends it with the task's ETag. */
export const StartsATask: Story = {
  play: async ({ canvasElement, args, userEvent }) => {
    await waitForStory(canvasElement);
    await userEvent.click(
      cardOf(canvasElement, taskId(3)).getByRole("button", { name: /^Start:/ }),
    );
    await expect(args.onAction).toHaveBeenCalledWith(
      expect.objectContaining({ id: taskId(3) }),
      "start",
    );
  },
};

/** Omar may assign but not change a task's status: only "Assign to me" on the cards that are not his. */
export const AssignOnly: Story = {
  args: {
    abilities: {
      canWrite: false,
      canAssign: true,
      subject: "synthetic-persona-omar",
    },
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.queryByRole("button", { name: /^(Start|Complete|Reopen):/ }),
    ).not.toBeInTheDocument();
    await expect(
      canvas.getAllByRole("button", { name: /^Assign to me:/ }),
    ).toHaveLength(4);
  },
};

/** Dr. Lee reads the queue: no buttons at all. */
export const ReadOnly: Story = {
  args: {
    abilities: {
      canWrite: false,
      canAssign: false,
      subject: "synthetic-persona-dr-lee",
    },
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.queryAllByRole("button")).toHaveLength(0);
  },
};

/**
 * Each column pages on its own (#305): a column with more tasks than its first page says so in its count ("3+") and ends
 * with its own "Load more", while the other columns show all of theirs.
 */
export const MoreInAColumn: Story = {
  args: { columns: columnsOf(sampleTasks, { open: true }) },
  play: async ({ canvas, canvasElement, args, userEvent }) => {
    await waitForStory(canvasElement);
    const open = within(canvas.getByRole("region", { name: "Open (3+)" }));
    await expect(
      canvas.getByRole("region", { name: "In progress (1)" }),
    ).toBeVisible();
    await expect(
      canvas.getAllByRole("button", { name: /^Load more/ }),
    ).toHaveLength(1);
    await userEvent.click(
      open.getByRole("button", { name: "Load more: Open" }),
    );
    await expect(args.columns[0]?.onLoadMore).toHaveBeenCalledOnce();
  },
};

/** A column with nothing in it says so. */
export const EmptyColumns: Story = {
  args: {
    columns: columnsOf(sampleTasks.filter((task) => task.status === "open")),
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      within(canvas.getByRole("region", { name: "Deferred (0)" })).getByText(
        "No tasks",
      ),
    ).toBeVisible();
  },
};

/**
 * No task in the view at all: the queue page shows `TaskQueueEmpty` in the board's place, worded for the view (here
 * "Mine"). When filters are set it says that they match nothing and offers to clear them instead.
 */
export const Empty: Story = {
  render: () => (
    <TaskQueueEmpty view="mine" filtered={false} onClearFilters={fn()} />
  ),
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("heading", { name: "Nothing assigned to you" }),
    ).toBeVisible();
    await expect(canvas.queryByRole("region")).not.toBeInTheDocument();
  },
};

/** The queue failed to load: the page shows the request's problem details with "Try again" in the board's place. */
export const Error: Story = {
  render: () => <FailedRequest onRetry={fn()} />,
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};
