import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, within } from "storybook/test";
import { settleAnimations } from "@/features/care-management/testing/animations";
import { AssignTaskDialog } from "@/features/coordination/tasks/AssignTaskDialog";

const meta = {
  title: "Coordination/Work queue/Assign task dialog",
  component: AssignTaskDialog,
  args: {
    title: "Follow up on missed milestone",
    open: true,
    onOpenChange: fn(),
    knownAssignees: ["synthetic-persona-cora", "synthetic-persona-omar"],
    onAssign: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof AssignTaskDialog>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * Assigns a task to someone else by user ID (there is no staff directory yet), with the assignees the queue has seen
 * as suggestions. The ID is checked before it is sent: required, no spaces, at most 256 characters.
 */
export const ChecksTheUserId: Story = {
  play: async ({ args, userEvent }) => {
    // The dialog renders in a portal, outside the story's canvas.
    const dialog = within(
      await screen.findByRole("dialog", { name: "Assign task" }),
    );
    const field = dialog.getByLabelText("User ID");

    await userEvent.click(dialog.getByRole("button", { name: "Assign task" }));
    await expect(field).toHaveAccessibleDescription(
      /^Enter the user ID of the person who gets the task\./,
    );
    await expect(field).toHaveAttribute("aria-invalid", "true");

    await userEvent.type(field, "two words");
    await userEvent.click(dialog.getByRole("button", { name: "Assign task" }));
    await expect(field).toHaveAccessibleDescription(
      /^A user ID has no spaces\./,
    );

    await userEvent.clear(field);
    await userEvent.type(field, "synthetic-persona-omar");
    await userEvent.click(dialog.getByRole("button", { name: "Assign task" }));
    await expect(args.onAssign).toHaveBeenCalledWith("synthetic-persona-omar");
    await settleAnimations();
  },
};
