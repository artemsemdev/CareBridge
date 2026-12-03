import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { OverviewTab } from "@/features/care-management/overview/OverviewTab";
import {
  buildCaseResponse,
  carePlanSummaryOf,
  fixtureToday,
  mixedCarePlan,
} from "@/features/care-management/testing/case-fixtures";

const meta = {
  title: "Care Management/Case overview",
  component: OverviewTab,
  args: {
    caseItem: buildCaseResponse({
      dischargeDate: "2026-11-25",
      openedAt: "2026-11-25T14:00:00+00:00",
      statusChangedAt: "2026-11-25T14:00:00+00:00",
      carePlan: {
        ...carePlanSummaryOf(mixedCarePlan),
        activatedAt: "2026-11-25T14:00:00+00:00",
      },
    }),
    etag: null,
    canChangeStatus: false,
    today: fixtureToday,
    onOpenCarePlan: fn(),
  },
} satisfies Meta<typeof OverviewTab>;

export default meta;
type Story = StoryObj<typeof meta>;

/** An active case a week after discharge: its key dates, and its plan half done with an overdue milestone next. */
export const ActiveCase: Story = {
  play: async ({ canvas, args, userEvent }) => {
    const dates = canvas.getByRole("region", { name: "Key dates" });
    await expect(dates).toHaveTextContent("Discharged25 Nov 2026");
    await expect(dates).toHaveTextContent("Active since25 Nov 2026");
    const progress = canvas.getByRole("region", { name: "Care plan progress" });
    await expect(progress).toHaveTextContent("3 of 6 milestones resolved");
    await expect(progress).toHaveTextContent("Overdue");

    await userEvent.click(
      canvas.getByRole("button", { name: "Open care plan" }),
    );
    await expect(args.onOpenCarePlan).toHaveBeenCalledOnce();
  },
};

/** A case on hold: why, and since when. */
export const OnHold: Story = {
  args: {
    caseItem: buildCaseResponse({
      status: "onHold",
      statusChangedAt: "2026-12-01T09:00:00+00:00",
      holdReason: "Patient travelling until 10 December.",
    }),
  },
  play: async ({ canvas }) => {
    const dates = canvas.getByRole("region", { name: "Key dates" });
    await expect(dates).toHaveTextContent("On hold since1 Dec 2026");
    await expect(dates).toHaveTextContent(
      "Hold reasonPatient travelling until 10 December.",
    );
  },
};

/** A closed case without a care plan: how it ended. */
export const ClosedWithoutPlan: Story = {
  args: {
    caseItem: buildCaseResponse({
      status: "closed",
      carePlan: null,
      outcome: "careTransferred",
      endedAt: "2026-12-02T16:00:00+00:00",
      statusChangedAt: "2026-12-02T16:00:00+00:00",
    }),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByText("This case has no care plan.")).toBeVisible();
    await expect(
      canvas.getByRole("region", { name: "Key dates" }),
    ).toHaveTextContent("OutcomeCare transferred");
    await expect(
      canvas.queryByRole("button", { name: "Open care plan" }),
    ).not.toBeInTheDocument();
  },
};
