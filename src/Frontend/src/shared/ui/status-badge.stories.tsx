import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { SeverityBadge, StatusBadge } from "@/shared/ui/status-badge";

const meta = {
  title: "UI/Status badge",
  component: StatusBadge,
  args: { tone: "success", children: "Resolved" },
} satisfies Meta<typeof StatusBadge>;

export default meta;
type Story = StoryObj<typeof meta>;

export const Default: Story = {
  play: async ({ canvas }) => {
    await expect(canvas.getByText("Resolved")).toBeVisible();
  },
};

/** The alert severities and the success tone, each with its own icon. */
export const Tones: Story = {
  tags: ["visual"],
  render: () => (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap gap-2">
        <SeverityBadge severity="critical" />
        <SeverityBadge severity="high" />
        <SeverityBadge severity="medium" />
        <SeverityBadge severity="informational" />
        <StatusBadge tone="success">Resolved</StatusBadge>
      </div>
      <div className="flex flex-wrap gap-2 rounded-xl border bg-card p-3">
        <SeverityBadge severity="critical" />
        <SeverityBadge severity="high" />
        <SeverityBadge severity="medium" />
        <SeverityBadge severity="informational" />
        <StatusBadge tone="success">Resolved</StatusBadge>
      </div>
    </div>
  ),
  play: async ({ canvas }) => {
    for (const label of ["Critical", "High", "Medium", "Informational"]) {
      await expect(canvas.getAllByText(label)).toHaveLength(2);
    }
  },
};
