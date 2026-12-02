import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";

const meta = {
  title: "States/Loading skeleton",
  component: LoadingSkeleton,
  args: { label: "Loading cases…" },
} satisfies Meta<typeof LoadingSkeleton>;

export default meta;
type Story = StoryObj<typeof meta>;

export const List: Story = {
  tags: ["visual"],
  play: async ({ canvas }) => {
    // One polite announcement; the shapes themselves are hidden from screen readers.
    await expect(canvas.getByRole("status")).toHaveTextContent(
      "Loading cases…",
    );
  },
};

export const Table: Story = {
  tags: ["visual"],
  args: { variant: "table", rows: 4 },
};

export const Cards: Story = {
  tags: ["visual"],
  args: { variant: "cards", rows: 3, label: "Loading dashboard…" },
};
