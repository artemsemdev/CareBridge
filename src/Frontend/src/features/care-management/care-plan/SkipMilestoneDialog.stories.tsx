import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, within } from "storybook/test";
import { SkipMilestoneDialog } from "@/features/care-management/care-plan/SkipMilestoneDialog";
import { mixedCarePlan } from "@/features/care-management/testing/case-fixtures";

const meta = {
  title: "Care Management/Skip milestone dialog",
  component: SkipMilestoneDialog,
  args: {
    milestone: mixedCarePlan.milestones[5],
    open: true,
    onOpenChange: fn(),
    onSkip: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof SkipMilestoneDialog>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Waits for the dialog's fade and zoom to finish, so the axe check after the story measures the colors at rest. */
async function settleAnimations() {
  await Promise.all(
    document
      .getAnimations()
      .map((animation) => animation.finished.catch(() => undefined)),
  );
}

/** The dialog names the milestone and starts on the reason. */
export const Open: Story = {
  play: async () => {
    const dialog = await screen.findByRole("dialog", {
      name: "Skip milestone",
    });
    await expect(dialog).toHaveAccessibleDescription("Thirty-day care review");
    await expect(within(dialog).getByLabelText("Reason")).toHaveFocus();
    await settleAnimations();
  },
};

/** An empty reason is refused here, before the API is asked. */
export const ReasonRequired: Story = {
  play: async ({ args, userEvent }) => {
    const dialog = await screen.findByRole("dialog", {
      name: "Skip milestone",
    });
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Skip milestone" }),
    );
    const reason = within(dialog).getByLabelText("Reason");
    await expect(reason).toHaveAccessibleDescription(
      /^Enter why this milestone does not apply to the patient\./,
    );
    await expect(reason).toHaveFocus();
    await expect(args.onSkip).not.toHaveBeenCalled();
    await settleAnimations();
  },
};
