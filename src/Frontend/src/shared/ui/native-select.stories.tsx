import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { Label } from "@/shared/ui/label";
import { NativeSelect, NativeSelectOption } from "@/shared/ui/native-select";

const meta = {
  title: "UI/Native select",
  component: NativeSelect,
} satisfies Meta<typeof NativeSelect>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The browser's own select, styled like the inputs: a short, fixed list such as a closing outcome. */
export const Outcomes: Story = {
  render: () => (
    <div className="flex max-w-sm flex-col gap-1.5">
      <Label htmlFor="outcome">Outcome</Label>
      <NativeSelect id="outcome" className="w-full" defaultValue="">
        <NativeSelectOption value="">Choose an outcome</NativeSelectOption>
        <NativeSelectOption value="goalsMet">Goals met</NativeSelectOption>
        <NativeSelectOption value="careTransferred">
          Care transferred
        </NativeSelectOption>
      </NativeSelect>
    </div>
  ),
  play: async ({ canvas, userEvent }) => {
    const select = canvas.getByRole("combobox", { name: "Outcome" });
    await userEvent.selectOptions(select, "Care transferred");
    await expect(select).toHaveValue("careTransferred");
  },
};
