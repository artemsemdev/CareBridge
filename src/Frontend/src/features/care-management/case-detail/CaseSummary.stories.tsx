import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect } from "storybook/test";
import { CaseSummary } from "@/features/care-management/case-detail/CaseSummary";
import { buildCaseResponse } from "@/features/care-management/testing/case-fixtures";

const meta = {
  title: "Care Management/Case summary",
  component: CaseSummary,
  args: { caseItem: buildCaseResponse() },
} satisfies Meta<typeof CaseSummary>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A case just opened at intake: active, with the activated care plan of its diagnosis's template. */
export const ActivatedPlan: Story = {
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { level: 1, name: "PT-900001" }),
    ).toBeVisible();
    const plan = canvas.getByRole("region", { name: "Care plan" });
    await expect(plan).toHaveTextContent("heart-failure, version 1");
    await expect(plan).toHaveTextContent("Milestones3");
  },
};

/** A case without a care plan. */
export const NoPlan: Story = {
  args: {
    caseItem: buildCaseResponse({ status: "closed", carePlan: null }),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByText("This case has no care plan.")).toBeVisible();
  },
};
