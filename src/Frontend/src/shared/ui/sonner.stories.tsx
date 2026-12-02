import type { Meta, StoryObj } from "@storybook/react-vite";
import { toast } from "sonner";
import { expect, screen, waitFor } from "storybook/test";
import { Button } from "@/shared/ui/button";
import { Toaster } from "@/shared/ui/sonner";

const meta = {
  title: "UI/Toast",
  component: Toaster,
} satisfies Meta<typeof Toaster>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The toast host (the shell renders one); `toast()` from sonner shows a message in it. */
export const Notification: Story = {
  render: () => (
    <>
      <Button
        variant="outline"
        onClick={() => {
          toast.success("Task completed", {
            description: "Outreach call for CB-1042 logged.",
          });
        }}
      >
        Complete task
      </Button>
      <Toaster />
    </>
  ),
  play: async ({ canvas, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("button", { name: "Complete task" }),
    );
    const toast = await screen.findByText("Task completed");
    // Visible once its entry animation has run.
    await waitFor(() => expect(toast).toBeVisible());
  },
};
