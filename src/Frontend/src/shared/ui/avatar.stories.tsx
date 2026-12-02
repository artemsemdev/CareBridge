import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { Avatar, AvatarFallback } from "@/shared/ui/avatar";

const meta = {
  title: "UI/Avatar",
  component: Avatar,
} satisfies Meta<typeof Avatar>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Initials only: CareBridge shows no profile photos (synthetic personas). */
export const Initials: Story = {
  render: () => (
    <div className="flex gap-3">
      <Avatar>
        <AvatarFallback>CO</AvatarFallback>
      </Avatar>
      <Avatar className="size-10">
        <AvatarFallback className="bg-primary text-primary-foreground">
          DL
        </AvatarFallback>
      </Avatar>
    </div>
  ),
  play: async ({ canvas }) => {
    await expect(canvas.getByText("CO")).toBeVisible();
    await expect(canvas.getByText("DL")).toBeVisible();
  },
};
