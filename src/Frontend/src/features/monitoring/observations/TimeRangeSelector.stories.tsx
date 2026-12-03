import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { TimeRangeSelector } from "@/features/monitoring/observations/TimeRangeSelector";

const meta = {
  title: "Monitoring/Time range selector",
  component: TimeRangeSelector,
  args: { value: "7d", onChange: fn() },
} satisfies Meta<typeof TimeRangeSelector>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Toggle buttons in a labelled group: the chosen range is pressed, and another one asks the page to change it. */
export const SevenDays: Story = {
  play: async ({ canvas, userEvent, args }) => {
    const group = canvas.getByRole("group", { name: "Time range" });
    await expect(group).toBeVisible();
    await expect(
      canvas.getByRole("button", { name: "7 days" }),
    ).toHaveAttribute("aria-pressed", "true");
    await userEvent.click(canvas.getByRole("button", { name: "48 hours" }));
    await expect(args.onChange).toHaveBeenCalledWith("48h");
  },
};
