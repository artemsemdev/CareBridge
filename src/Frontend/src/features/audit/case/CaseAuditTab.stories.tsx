import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { CaseAuditTab } from "@/features/audit/case/CaseAuditTab";
import { auditCaseId } from "@/features/audit/testing/audit-fixtures";
import { waitForStory, withRouter } from "../../../../.storybook/router";

const meta = {
  title: "Audit/Case audit tab",
  component: CaseAuditTab,
  decorators: [withRouter(`/cases/${auditCaseId}?tab=audit`)],
  args: { caseId: auditCaseId },
} satisfies Meta<typeof CaseAuditTab>;

export default meta;
type Story = StoryObj<typeof meta>;

/** The operations manager's Audit tab: a link to the case's records in the audit log. */
export const Default: Story = {
  play: async ({ canvas, canvasElement }) => {
    await waitForStory(canvasElement);
    await expect(
      canvas.getByRole("link", { name: "Open the case's audit trail" }),
    ).toHaveAttribute("href", `/audit?caseId=${auditCaseId}`);
  },
};
