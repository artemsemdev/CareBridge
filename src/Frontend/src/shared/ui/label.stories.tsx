import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { Input } from "@/shared/ui/input";
import { Label } from "@/shared/ui/label";

const meta = {
  title: "UI/Label",
  component: Label,
} satisfies Meta<typeof Label>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A visible label tied to its control with `htmlFor`: clicking it focuses the input. */
export const WithInput: Story = {
  render: () => (
    <div className="flex max-w-xs flex-col gap-1.5">
      <Label htmlFor="story-patient-ref">Patient reference</Label>
      <Input id="story-patient-ref" placeholder="PT-000123" />
    </div>
  ),
  play: async ({ canvas, userEvent }) => {
    await userEvent.click(canvas.getByText("Patient reference"));
    await expect(canvas.getByLabelText("Patient reference")).toHaveFocus();
  },
};
