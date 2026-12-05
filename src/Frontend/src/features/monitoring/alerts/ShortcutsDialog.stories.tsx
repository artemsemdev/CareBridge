import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, within } from "storybook/test";
import { settleAnimations } from "@/features/care-management/testing/animations";
import { ShortcutsDialog } from "@/features/monitoring/alerts/ShortcutsDialog";

const meta = {
  title: "Monitoring/Alert queue/Shortcuts dialog",
  component: ShortcutsDialog,
  args: { open: true, onOpenChange: fn(), canTriage: true },
} satisfies Meta<typeof ShortcutsDialog>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Every shortcut of the queue, from the same table the keyboard handler reads. */
export const Triage: Story = {
  play: async () => {
    const dialog = await screen.findByRole("dialog", {
      name: "Keyboard shortcuts",
    });
    await settleAnimations();
    for (const description of [
      "Next alert",
      "Select or deselect the alert",
      "Acknowledge the alert",
      "Resolve the alert, with a note",
      "Acknowledge the selected alerts",
      "Show the keyboard shortcuts",
    ]) {
      await expect(within(dialog).getByText(description)).toBeVisible();
    }
    // WCAG 2.1.4: the single-character shortcuts can be turned off.
    await expect(
      within(dialog).getByRole("checkbox", { name: "Single-key shortcuts" }),
    ).toBeVisible();
    await settleAnimations();
  },
};

/** For a role that may only read the queue: the shortcuts that change alerts are left out. */
export const ReadOnly: Story = {
  args: { canTriage: false },
  play: async () => {
    const dialog = await screen.findByRole("dialog", {
      name: "Keyboard shortcuts",
    });
    await settleAnimations();
    await expect(within(dialog).getByText("Next alert")).toBeVisible();
    await expect(
      within(dialog).queryByText("Acknowledge the alert"),
    ).not.toBeInTheDocument();
    await settleAnimations();
  },
};
