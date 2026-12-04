import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { KpiCards } from "@/features/insights/dashboard/KpiCards";
import {
  emptyDashboard,
  sampleDashboard,
} from "@/features/insights/testing/insights-fixtures";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Insights/Key figures",
  component: KpiCards,
  decorators: [withRouter("/insights")],
  args: {
    summary: sampleDashboard,
    links: { cases: true, alerts: true, tasks: true },
  },
} satisfies Meta<typeof KpiCards>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * A busy day: the open alerts card is ringed and says "1 critical" in words, every card that has a filtered screen
 * links to it, and the readmission figure says it is a proxy over synthetic data.
 */
export const Busy: Story = {
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    const alerts = canvas.getByRole("article", { name: "Open alerts" });
    await expect(alerts).toHaveTextContent("1 critical");
    await expect(alerts).toHaveAttribute("data-urgent", "true");
    await expect(
      canvas.getByRole("link", { name: "View critical alerts" }),
    ).toHaveAttribute("href", "/alerts?severity=critical");
    await expect(
      canvas.getByRole("link", { name: "View overdue tasks" }),
    ).toHaveAttribute("href", "/tasks?view=overdue");
    await expect(
      canvas.getByRole("article", { name: "Readmission risk (30-day proxy)" }),
    ).toHaveTextContent("A proxy, not a prediction");
  },
};

/** A fresh database: every figure is zero, nothing is ringed, and the risk proxy has no recently discharged case. */
export const Empty: Story = {
  args: { summary: emptyDashboard() },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("article", { name: "Open alerts" }),
    ).toHaveTextContent("None critical");
    await expect(
      canvas.getByRole("article", { name: "Readmission risk (30-day proxy)" }),
    ).toHaveTextContent("None");
  },
};

/** Without the permissions of the filtered screens, the cards show their figures without links. */
export const WithoutLinks: Story = {
  args: { links: { cases: false, alerts: false, tasks: false } },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(canvas.queryAllByRole("link")).toHaveLength(0);
  },
};
