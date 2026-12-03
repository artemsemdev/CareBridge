import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, within } from "storybook/test";
import { CloseCaseDialog } from "@/features/care-management/overview/CloseCaseDialog";
import { settleAnimations } from "@/features/care-management/testing/animations";

const meta = {
  title: "Care Management/Close case dialog",
  component: CloseCaseDialog,
  args: {
    patientRef: "PT-900001",
    cancelsPlan: true,
    open: true,
    onOpenChange: fn(),
    onClose: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof CloseCaseDialog>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The dialog names the case, says the care plan is canceled, and offers the API's outcomes. */
export const Open: Story = {
  play: async () => {
    const dialog = await screen.findByRole("dialog", { name: "Close case" });
    await expect(dialog).toHaveAccessibleDescription(
      "PT-900001. A closed case cannot be reopened, and its care plan is canceled.",
    );
    const outcome = within(dialog).getByLabelText("Outcome");
    await expect(outcome).toHaveValue("");
    await expect(within(outcome).getAllByRole("option")).toHaveLength(6);
    await settleAnimations();
  },
};

/** A case whose plan has already ended: closing it changes no plan, so the dialog does not mention one. */
export const PlanAlreadyEnded: Story = {
  args: { cancelsPlan: false },
  play: async () => {
    const dialog = await screen.findByRole("dialog", { name: "Close case" });
    await expect(dialog).toHaveAccessibleDescription(
      "PT-900001. A closed case cannot be reopened.",
    );
    await settleAnimations();
  },
};

/** Without an outcome the form is refused here; with one, the case is closed with it. */
export const OutcomeRequired: Story = {
  play: async ({ args, userEvent }) => {
    const dialog = await screen.findByRole("dialog", { name: "Close case" });
    const submit = within(dialog).getByRole("button", { name: "Close case" });
    await userEvent.click(submit);
    const outcome = within(dialog).getByLabelText("Outcome");
    await expect(outcome).toHaveAccessibleDescription(
      "Choose how the case ended.",
    );
    await expect(outcome).toHaveFocus();
    await expect(args.onClose).not.toHaveBeenCalled();

    await userEvent.selectOptions(outcome, "Care transferred");
    await userEvent.click(submit);
    await expect(args.onClose).toHaveBeenCalledWith("careTransferred");
    await settleAnimations();
  },
};
