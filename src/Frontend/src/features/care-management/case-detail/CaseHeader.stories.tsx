import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { CaseHeader } from "@/features/care-management/case-detail/CaseHeader";
import { buildCaseResponse } from "@/features/care-management/testing/case-fixtures";

const meta = {
  title: "Care Management/Case header",
  component: CaseHeader,
  args: { caseItem: buildCaseResponse() },
} satisfies Meta<typeof CaseHeader>;

export default meta;
type Story = StoryObj<typeof meta>;

/** An active case: the patient reference as the page heading, its status, diagnosis, discharge and template. */
export const Active: Story = {
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { level: 1, name: "PT-900001" }),
    ).toBeVisible();
    await expect(canvas.getByText("Active")).toBeVisible();
    await expect(canvas.getByText("I50.9")).toBeVisible();
    await expect(canvas.getByText("28 Nov 2026")).toBeVisible();
    await expect(canvas.getByText("heart-failure")).toBeVisible();
  },
};

/** A readmitted case whose plan was canceled, and a case without a plan. */
export const WithoutPlan: Story = {
  args: {
    caseItem: buildCaseResponse({ status: "readmitted", carePlan: null }),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByText("Readmitted")).toBeVisible();
    await expect(canvas.getByText("None")).toBeVisible();
  },
};
