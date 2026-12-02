import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { Separator } from "@/shared/ui/separator";

const meta = {
  title: "UI/Separator",
  component: Separator,
} satisfies Meta<typeof Separator>;

export default meta;
type Story = StoryObj<typeof meta>;

export const HorizontalAndVertical: Story = {
  render: () => (
    <div className="flex max-w-sm flex-col gap-3 text-sm">
      <p>Discharge summary</p>
      <Separator />
      <div className="flex h-5 items-center gap-3">
        <span>Cases</span>
        <Separator orientation="vertical" />
        <span>Tasks</span>
        <Separator orientation="vertical" />
        <span>Alerts</span>
      </div>
    </div>
  ),
  play: async ({ canvasElement }) => {
    // Decorative separators are hidden from assistive technology (role="none").
    await expect(
      canvasElement.querySelectorAll('[data-slot="separator"]'),
    ).toHaveLength(3);
  },
};
