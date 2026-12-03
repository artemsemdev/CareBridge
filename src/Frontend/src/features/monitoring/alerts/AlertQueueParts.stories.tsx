import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import {
  AlertQueueEmpty,
  AlertQueueFooter,
  BulkActionBar,
} from "@/features/monitoring/alerts/AlertQueueParts";

const meta = {
  title: "Monitoring/Alert queue/Parts",
  component: AlertQueueEmpty,
  args: { filtered: false, onClearFilters: fn() },
} satisfies Meta<typeof AlertQueueEmpty>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Nothing needs anyone: no open or acknowledged alert. */
export const Empty: Story = {
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "No alerts to triage" }),
    ).toBeVisible();
  },
};

/** The filters match nothing: the way out is one button. */
export const NoMatch: Story = {
  args: { filtered: true },
  play: async ({ args, canvas, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("button", { name: "Clear filters" }),
    );
    await expect(args.onClearFilters).toHaveBeenCalledOnce();
  },
};

/** The selection's actions; Acknowledge selected also answers Shift+A. */
export const SelectionActions: Story = {
  render: () => (
    <BulkActionBar
      count={3}
      running={false}
      onAcknowledge={fn()}
      onClear={fn()}
    />
  ),
  play: async ({ canvas }) => {
    const region = canvas.getByRole("region", { name: "Selected alerts" });
    await expect(region).toHaveTextContent("3 alerts selected");
    await expect(
      canvas.getByRole("button", { name: "Acknowledge selected" }),
    ).toHaveAttribute("aria-keyshortcuts", "Shift+A");
  },
};

/** Below the rows while the API has more: the count and Load more. */
export const MoreToLoad: Story = {
  render: () => (
    <AlertQueueFooter count={25} hasMore loading={false} onLoadMore={fn()} />
  ),
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "Showing the first 25 alerts.",
    );
    await expect(
      canvas.getByRole("button", { name: "Load more" }),
    ).toBeEnabled();
  },
};
