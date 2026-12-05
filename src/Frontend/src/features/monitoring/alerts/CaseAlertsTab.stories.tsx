import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, within } from "storybook/test";
import { CaseAlertsCard } from "@/features/monitoring/alerts/CaseAlertsCard";
import { CaseAlertsTab } from "@/features/monitoring/alerts/CaseAlertsTab";
import { visualSampleAlerts } from "@/features/monitoring/testing/alert-fixtures";
import { fixtureCaseId } from "@/features/monitoring/testing/observation-fixtures";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Monitoring/Case alerts tab",
  component: CaseAlertsTab,
  decorators: [withRouter(`/cases/${fixtureCaseId}?tab=alerts`)],
  args: {
    caseId: fixtureCaseId,
    alerts: (
      <CaseAlertsCard caseId={fixtureCaseId} alerts={visualSampleAlerts} />
    ),
  },
} satisfies Meta<typeof CaseAlertsTab>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * The Alerts tab of a case: its unresolved alerts, most severe first, with the link to triage them in the queue filtered
 * to the case, then the link to the case's resolved alerts there.
 */
export const WithAlerts: Story = {
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    const list = canvas.getByRole("list", { name: "Alerts" });
    await expect(within(list).getAllByRole("listitem")).toHaveLength(6);
    await expect(
      canvas.getByRole("link", { name: "View in alert queue" }),
    ).toHaveAttribute("href", `/alerts?caseId=${fixtureCaseId}`);
    await expect(
      canvas.getByRole("link", { name: "resolved alerts of this case" }),
    ).toHaveAttribute(
      "href",
      `/alerts?caseId=${fixtureCaseId}&status=resolved`,
    );
  },
};

/** No open alert: the card says so, and the case's resolved alerts are still a link away. */
export const NoOpenAlerts: Story = {
  args: {
    alerts: <CaseAlertsCard caseId={fixtureCaseId} alerts={[]} />,
  },
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByText("No open alerts for this case."),
    ).toBeVisible();
    await expect(
      canvas.getByRole("link", { name: "resolved alerts of this case" }),
    ).toBeVisible();
  },
};
