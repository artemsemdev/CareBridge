import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, within } from "storybook/test";
import { PutOnHoldDialog } from "@/features/care-management/overview/PutOnHoldDialog";
import { settleAnimations } from "@/features/care-management/testing/animations";

const meta = {
  title: "Care Management/Put case on hold dialog",
  component: PutOnHoldDialog,
  args: {
    patientRef: "PT-900001",
    open: true,
    onOpenChange: fn(),
    onPutOnHold: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof PutOnHoldDialog>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The dialog names the case and starts on the reason. */
export const Open: Story = {
  play: async () => {
    const dialog = await screen.findByRole("dialog", {
      name: "Put case on hold",
    });
    await expect(dialog).toHaveAccessibleDescription("PT-900001");
    await expect(within(dialog).getByLabelText("Reason")).toHaveFocus();
    await settleAnimations();
  },
};

/** An empty reason is refused here, before the API is asked; a reason is sent trimmed. */
export const ReasonRequired: Story = {
  play: async ({ args, userEvent }) => {
    const dialog = await screen.findByRole("dialog", {
      name: "Put case on hold",
    });
    const submit = within(dialog).getByRole("button", { name: "Put on hold" });
    await userEvent.click(submit);
    const reason = within(dialog).getByLabelText("Reason");
    await expect(reason).toHaveAccessibleDescription(
      /^Enter why follow-up pauses for this patient\./,
    );
    await expect(reason).toHaveFocus();
    await expect(args.onPutOnHold).not.toHaveBeenCalled();

    await userEvent.type(reason, "  Patient travelling until 10 December. ");
    await userEvent.click(submit);
    await expect(args.onPutOnHold).toHaveBeenCalledWith(
      "Patient travelling until 10 December.",
    );
    await settleAnimations();
  },
};
