import type { Meta, StoryObj } from "@storybook/react-vite";
import { ClipboardCheckIcon } from "lucide-react";
import { expect, fn } from "storybook/test";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";

const onCreate = fn();

const meta = {
  title: "States/Empty state",
  component: EmptyState,
  args: {
    icon: ClipboardCheckIcon,
    title: "No open tasks",
    description: "Tasks appear here when a care plan or an alert needs work.",
  },
} satisfies Meta<typeof EmptyState>;

export default meta;
type Story = StoryObj<typeof meta>;

export const WithAction: Story = {
  tags: ["visual"],
  args: {
    action: (
      <Button size="sm" onClick={onCreate}>
        Create a task
      </Button>
    ),
  },
  play: async ({ canvas, userEvent }) => {
    await expect(
      canvas.getByRole("heading", { level: 2, name: "No open tasks" }),
    ).toBeVisible();
    await userEvent.click(
      canvas.getByRole("button", { name: "Create a task" }),
    );
    await expect(onCreate).toHaveBeenCalledOnce();
  },
};

export const TextOnly: Story = {
  args: { icon: undefined, headingLevel: 3 },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { level: 3, name: "No open tasks" }),
    ).toBeVisible();
  },
};
