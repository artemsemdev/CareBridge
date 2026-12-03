import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, within } from "storybook/test";
import { MarkReadmittedDialog } from "@/features/care-management/overview/MarkReadmittedDialog";
import { settleAnimations } from "@/features/care-management/testing/animations";

const meta = {
  title: "Care Management/Mark readmitted dialog",
  component: MarkReadmittedDialog,
  args: {
    patientRef: "PT-900001",
    cancelsPlan: true,
    open: true,
    onOpenChange: fn(),
    onConfirm: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof MarkReadmittedDialog>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The confirmation says what a readmission ends, and records it only on its own button. */
export const Confirm: Story = {
  play: async ({ args, userEvent }) => {
    const dialog = await screen.findByRole("dialog", {
      name: "Mark patient readmitted",
    });
    await expect(dialog).toHaveAccessibleDescription(
      "PT-900001 was admitted to hospital again. This ends the case for good and cancels its care plan.",
    );
    await settleAnimations();
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Mark readmitted" }),
    );
    await expect(args.onConfirm).toHaveBeenCalledOnce();
  },
};
