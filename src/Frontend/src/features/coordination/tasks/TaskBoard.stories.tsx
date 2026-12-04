import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { TaskBoard } from "@/features/coordination/tasks/TaskBoard";
import {
  coraSubject,
  sampleTasks,
  taskFixtureNow,
  taskId,
} from "@/features/coordination/testing/task-fixtures";
import { withFixedNow } from "../../../../.storybook/clock";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Coordination/Work queue/Board",
  component: TaskBoard,
  decorators: [withFixedNow(taskFixtureNow), withRouter("/tasks?view=team")],
  args: {
    tasks: sampleTasks,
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
    throw new Error(`No card for task ${id}`);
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

/** A column with nothing in it says so. */
export const EmptyColumns: Story = {
  args: { tasks: sampleTasks.filter((task) => task.status === "open") },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      within(canvas.getByRole("region", { name: "Deferred (0)" })).getByText(
        "No tasks",
      ),
    ).toBeVisible();
  },
};
