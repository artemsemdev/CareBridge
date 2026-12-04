import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { TaskTable } from "@/features/coordination/tasks/TaskTable";
import {
  coraSubject,
  sampleTasks,
  taskFixtureNow,
} from "@/features/coordination/testing/task-fixtures";
import { withFixedNow } from "../../../../.storybook/clock";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Coordination/Work queue/List",
  component: TaskTable,
  decorators: [
    withFixedNow(taskFixtureNow),
    withRouter("/tasks?view=team&layout=list"),
  ],
  args: {
    tasks: sampleTasks,
    search: { view: "team", layout: "list" },
    abilities: { canWrite: true, canAssign: true, subject: coraSubject },
    onAction: fn(),
    onAssignToMe: fn(),
  },
} satisfies Meta<typeof TaskTable>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * The team's tasks as a table in the API's order (earliest due first): priority, title and type, status, SLA, assignee,
 * case and actions. Every control names its task, so a screen reader's list of buttons tells them apart.
 */
export const TeamList: Story = {
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    const table = canvas.getByRole("table", {
      name: /^Tasks, earliest due first/,
    });
    await expect(within(table).getAllByRole("row")).toHaveLength(6);
    await expect(
      canvas.getAllByRole("link", { name: /^View case:/ }),
    ).toHaveLength(5);
    await expect(
      canvas.getByRole("button", {
        name: "Start: Follow up on missed milestone",
      }),
    ).toBeVisible();
  },
};

/** While new filters load, the old rows stay and the table is marked busy. */
export const Busy: Story = {
  args: { busy: true },
  play: async ({ canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvasElement.querySelector("[aria-busy]")).not.toBeNull();
  },
};
