import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { TaskDetails } from "@/features/coordination/tasks/TaskDetails";
import { TaskNoticeAlert } from "@/features/coordination/tasks/TaskNoticeAlert";
import {
  buildTask,
  coraSubject,
  sampleTasks,
  taskFixtureNow,
} from "@/features/coordination/testing/task-fixtures";
import { withFixedNow } from "../../../../.storybook/clock";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const [urgent, , missedMilestone, , manual] = sampleTasks;
if (
  urgent === undefined ||
  missedMilestone === undefined ||
  manual === undefined
) {
  throw new Error("The sample tasks changed.");
}

/**
 * The drawer's body as the sheet shows it (`TaskDrawer` renders it in a portal, which a screenshot of the story root
 * would miss): framed here like the sheet, with its title.
 */
const meta = {
  title: "Coordination/Work queue/Drawer",
  component: TaskDetails,
  decorators: [
    (Story, { args }) => (
      <section
        aria-labelledby="drawer-title"
        className="flex max-w-lg flex-col gap-4 border bg-background p-4 text-foreground shadow-lg"
      >
        <h2 id="drawer-title" className="font-medium">
          {args.task.title}
        </h2>
        <Story />
      </section>
    ),
    withFixedNow(taskFixtureNow),
    withRouter("/tasks"),
  ],
  args: {
    task: urgent,
    abilities: { canWrite: true, canAssign: true, subject: coraSubject },
    onAction: fn(),
    onAssignToMe: fn(),
    onAssignOther: fn(),
  },
} satisfies Meta<typeof TaskDetails>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * Cora's urgent alert follow-up, in progress and overdue: every action its status allows (complete, reopen, defer,
 * cancel), reassignment, a link to the alert in the queue and to the case, and its history from the API's timestamps.
 */
export const InProgressOverdue: Story = {
  tags: ["visual"],
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    const actions = within(canvas.getByRole("region", { name: "Actions" }));
    await expect(
      actions.getAllByRole("button").map((button) => button.textContent),
    ).toEqual([
      "Complete",
      "Reopen",
      "Defer",
      "Cancel task",
      "Assign to someone else",
    ]);
    await expect(canvas.getByText("Overdue by 30 min")).toBeVisible();
    await expect(
      canvas.getByRole("link", { name: "View the alert in the alert queue" }),
    ).toBeVisible();
    await expect(
      within(canvas.getByRole("region", { name: "History" })).getAllByRole(
        "listitem",
      ),
    ).toHaveLength(3);
  },
};

/** An unassigned missed-milestone follow-up: start it (which takes it) or assign it; it links to the care plan. */
export const Unassigned: Story = {
  args: { task: missedMilestone },
  play: async ({ canvas, args, userEvent, canvasElement }) => {
    await waitForStory(canvasElement);
    await userEvent.click(
      canvas.getByRole("button", { name: `Assign to me: ${args.task.title}` }),
    );
    await expect(args.onAssignToMe).toHaveBeenCalledOnce();
    await expect(
      canvas.getByRole("link", { name: "View the milestone on the care plan" }),
    ).toBeVisible();
  },
};

/** Omar's manual task, seen by Cora: she may not start it, and the drawer says why. */
export const AssignedToSomeoneElse: Story = {
  args: { task: manual },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByText(
        "It is assigned to someone else: reassign it before starting it.",
      ),
    ).toBeVisible();
    await expect(canvas.getByText("What to do")).toBeVisible();
  },
};

/** After a `412`: the drawer says the task changed and was read again. */
export const ChangedElsewhere: Story = {
  args: {
    notice: (
      <TaskNoticeAlert
        notice={{ kind: "stale", change: "start", title: urgent.title }}
        onDismiss={fn()}
      />
    ),
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "The task changed",
    );
  },
};

/** After a `409`: the change was refused, with the API's reason. */
export const NotAllowed: Story = {
  args: {
    notice: (
      <TaskNoticeAlert
        notice={{
          kind: "refused",
          change: "complete",
          title: urgent.title,
          detail:
            "The task is canceled; complete is not allowed in that status.",
        }}
        onDismiss={fn()}
      />
    ),
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "The change was not allowed",
    );
  },
};

/** A completed task: no actions left, and its history ends with who completed it. */
export const Completed: Story = {
  args: {
    task: buildTask(8, {
      status: "completed",
      assigneeId: coraSubject,
      assignedAt: "2026-12-03T09:40:00.000Z",
      startedAt: "2026-12-03T09:41:00.000Z",
      completedAt: "2026-12-03T09:55:00.000Z",
      completedBy: coraSubject,
    }),
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      within(canvas.getByRole("region", { name: "Actions" })).queryAllByRole(
        "button",
      ),
    ).toHaveLength(0);
    await expect(canvas.getByText("Completed by you")).toBeVisible();
  },
};

/** Dr. Lee reads the task: the drawer says the role cannot change it. */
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
    await expect(
      canvas.getByText("Your role can read tasks but not change them."),
    ).toBeVisible();
  },
};
