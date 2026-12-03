import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, within } from "storybook/test";
import { settleAnimations } from "@/features/care-management/testing/animations";
import { ResolveAlertDialog } from "@/features/monitoring/alerts/ResolveAlertDialog";
import { sampleAlerts } from "@/features/monitoring/testing/alert-fixtures";

const meta = {
  title: "Monitoring/Alert queue/Resolve dialog",
  component: ResolveAlertDialog,
  args: {
    alert: sampleAlerts[3],
    open: true,
    onOpenChange: fn(),
    onResolve: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof ResolveAlertDialog>;

export default meta;
type Story = StoryObj<typeof meta>;

async function findDialog() {
  return screen.findByRole("dialog", { name: "Resolve alert" });
}

/** The dialog names the alert and starts on the note. */
export const Open: Story = {
  play: async () => {
    const dialog = await findDialog();
    await expect(dialog).toHaveAccessibleDescription("High heart rate");
    await expect(
      within(dialog).getByLabelText("Resolution note"),
    ).toHaveFocus();
    await settleAnimations();
  },
};

/** A blank note is refused here, before the API is asked; the message describes the field, which keeps the focus. */
export const NoteRequired: Story = {
  play: async ({ args, userEvent }) => {
    const dialog = await findDialog();
    await userEvent.type(
      within(dialog).getByLabelText("Resolution note"),
      "  ",
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Resolve alert" }),
    );
    const note = within(dialog).getByLabelText("Resolution note");
    await expect(note).toHaveAccessibleDescription(
      /^Enter what was done about the alert\./,
    );
    await expect(note).toHaveAttribute("aria-invalid", "true");
    await expect(args.onResolve).not.toHaveBeenCalled();
    await settleAnimations();
  },
};

/** A note is sent trimmed. */
export const Resolves: Story = {
  play: async ({ args, userEvent }) => {
    const dialog = await findDialog();
    await userEvent.type(
      within(dialog).getByLabelText("Resolution note"),
      " Called the patient. ",
    );
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Resolve alert" }),
    );
    await expect(args.onResolve).toHaveBeenCalledWith("Called the patient.");
    await settleAnimations();
  },
};
