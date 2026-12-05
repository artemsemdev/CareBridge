import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { TaskQueueEmpty } from "@/features/coordination/tasks/TaskQueueParts";
import { TaskTable } from "@/features/coordination/tasks/TaskTable";
import {
  coraSubject,
  sampleTasks,
  taskFixtureNow,
} from "@/features/coordination/testing/task-fixtures";
import { withFixedNow } from "../../../../.storybook/clock";
import { FailedRequest } from "../../../../.storybook/request-states";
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

/**
 * No task in the view: the queue page shows `TaskQueueEmpty` in the table's place, worded for the view (here the
 * team's). When filters are set it says that they match nothing and offers to clear them instead.
 */
export const Empty: Story = {
  render: () => (
    <TaskQueueEmpty view="team" filtered={false} onClearFilters={fn()} />
  ),
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("heading", { name: "No tasks" }),
    ).toBeVisible();
    await expect(canvas.queryByRole("table")).not.toBeInTheDocument();
  },
};

/** The queue failed to load: the page shows the request's problem details with "Try again" in the table's place. */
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
