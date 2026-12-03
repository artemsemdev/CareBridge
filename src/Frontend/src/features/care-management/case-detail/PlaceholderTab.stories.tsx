import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { PlaceholderTab } from "@/features/care-management/case-detail/PlaceholderTab";

const meta = {
  title: "Care Management/Case tab placeholder",
  component: PlaceholderTab,
  args: { tab: "observations" },
} satisfies Meta<typeof PlaceholderTab>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A tab whose bounded context is still to come says which context brings it. */
export const Observations: Story = {
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", {
        name: "Observations arrive with Monitoring",
      }),
    ).toBeVisible();
  },
};

export const Timeline: Story = {
  args: { tab: "timeline" },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", {
        name: "The timeline arrives with Insights",
      }),
    ).toBeVisible();
  },
};
