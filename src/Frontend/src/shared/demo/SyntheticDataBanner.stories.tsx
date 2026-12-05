import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { SyntheticDataBanner } from "@/shared/demo/SyntheticDataBanner";

const meta = {
  title: "Demo/Synthetic data banner",
  component: SyntheticDataBanner,
  parameters: { layout: "fullscreen" },
} satisfies Meta<typeof SyntheticDataBanner>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The demo data's last reset, as `GET /bff/demo/status` reports it (#99), in UTC. */
export const WithResetTime: Story = {
  tags: ["visual"],
  args: { lastResetAt: "2026-12-05T06:00:00Z" },
  play: async ({ canvas }) => {
    const banner = canvas.getByRole("region", {
      name: "Synthetic data notice",
    });
    await expect(banner).toHaveTextContent(
      "Synthetic data — not a medical device",
    );
    await expect(banner).toHaveTextContent(
      "Demo data last reset 5 Dec 2026, 06:00 UTC",
    );
  },
};

/** Before the first reset, or while the BFF has no status endpoint (`404`): the notice alone. */
export const WithoutResetTime: Story = {
  args: { lastResetAt: null },
  play: async ({ canvas }) => {
    const banner = canvas.getByRole("region", {
      name: "Synthetic data notice",
    });
    await expect(banner).toHaveTextContent(
      "Synthetic data — not a medical device",
    );
    await expect(banner).not.toHaveTextContent("last reset");
  },
};
