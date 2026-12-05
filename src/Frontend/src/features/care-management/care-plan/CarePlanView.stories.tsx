import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, screen, waitFor, within } from "storybook/test";
import { CarePlanView } from "@/features/care-management/care-plan/CarePlanView";
import { NoCarePlan } from "@/features/care-management/care-plan/NoCarePlan";
import {
  buildCarePlan,
  fixtureToday,
  mixedCarePlan,
} from "@/features/care-management/testing/case-fixtures";
import { FailedRequest } from "../../../../.storybook/request-states";

const meta = {
  title: "Care Management/Care plan",
  component: CarePlanView,
  args: {
    plan: mixedCarePlan,
    today: fixtureToday,
    canChange: true,
    onComplete: fn(() => Promise.resolve()),
    onSkip: fn(() => Promise.resolve()),
  },
} satisfies Meta<typeof CarePlanView>;

export default meta;
type Story = StoryObj<typeof meta>;

/**
 * A plan a week after discharge with a milestone in every state, by due date: completed, missed, skipped, overdue,
 * due today and upcoming. Only the open ones offer Complete and Skip.
 */
export const Milestones: Story = {
  tags: ["visual"],
  play: async ({ canvas }) => {
    const list = canvas.getByRole("list", { name: "Milestones by due date" });
    const states = within(list)
      .getAllByRole("listitem")
      .map(
        (item) =>
          within(item).getByText(
            /^(Completed|Missed|Skipped|Overdue|Due|Upcoming)$/,
          ).textContent,
      );
    await expect(states).toEqual([
      "Completed",
      "Missed",
      "Skipped",
      "Overdue",
      "Due",
      "Upcoming",
    ]);
    await expect(
      canvas.getByRole("progressbar", { name: "Care plan progress" }),
    ).toHaveAttribute("aria-valuetext", "3 of 6 milestones resolved");
    await expect(
      canvas.getAllByRole("button", { name: /^Complete / }),
    ).toHaveLength(3);
  },
};

/** Complete sends the milestone; the tab around the view makes the change. */
export const Complete: Story = {
  play: async ({ canvas, args, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("button", {
        name: "Complete Daily weight log reviewed",
      }),
    );
    await expect(args.onComplete).toHaveBeenCalledWith(
      expect.objectContaining({ code: "daily-weight" }),
    );
  },
};

/** Skipping asks for a reason first: an empty one is refused, with the message on the field. */
export const SkipWithReason: Story = {
  play: async ({ canvas, args, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("button", { name: "Skip Thirty-day care review" }),
    );
    const dialog = await screen.findByRole("dialog", {
      name: "Skip milestone",
    });
    const reason = within(dialog).getByLabelText("Reason");
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Skip milestone" }),
    );
    await expect(reason).toHaveAttribute("aria-invalid", "true");
    await expect(args.onSkip).not.toHaveBeenCalled();

    await userEvent.type(reason, "Transferred to the community heart team.");
    await userEvent.click(
      within(dialog).getByRole("button", { name: "Skip milestone" }),
    );
    await expect(args.onSkip).toHaveBeenCalledWith(
      expect.objectContaining({ code: "thirty-day-review" }),
      "Transferred to the community heart team.",
    );
    // Wait for the dialog to finish closing, so the axe check sees the page at rest.
    await waitFor(async () => {
      await expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });
  },
};

/** While a change is sent, its button says so and every action waits. */
export const Completing: Story = {
  args: {
    running: {
      milestoneId: mixedCarePlan.milestones[3]?.id ?? "",
      action: "complete",
    },
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByText("Completing…")).toBeVisible();
    for (const button of canvas.getAllByRole("button")) {
      await expect(button).toBeDisabled();
    }
  },
};

/** A role with `careplans.read` only (operations managers) sees the plan without the actions. */
export const ReadOnly: Story = {
  args: { canChange: false },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText("Your role can read this plan but not change it."),
    ).toBeVisible();
    await expect(canvas.queryAllByRole("button")).toHaveLength(0);
  },
};

/** A case without a care plan: the Care plan tab shows `NoCarePlan` in the plan's place, and asks the API for nothing. */
export const Empty: Story = {
  render: () => <NoCarePlan />,
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "No care plan" }),
    ).toBeVisible();
    await expect(canvas.queryByRole("list")).not.toBeInTheDocument();
  },
};

/** The plan failed to load: the Care plan tab shows the request's problem details with "Try again" in its place. */
export const Error: Story = {
  render: () => <FailedRequest onRetry={fn()} />,
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};

/** A completed plan: every milestone is resolved and nothing can change. */
export const CompletedPlan: Story = {
  args: {
    plan: buildCarePlan({
      status: "completed",
      endedAt: "2026-12-12T10:00:00+00:00",
      milestones: mixedCarePlan.milestones.map((milestone) =>
        milestone.status === "pending" || milestone.status === "due"
          ? {
              ...milestone,
              status: "completed",
              resolvedAt: "2026-12-12T10:00:00+00:00",
              completedBy: { kind: "task", referenceId: null },
            }
          : milestone,
      ),
    }),
  },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByText("Every milestone is resolved, so the plan is complete."),
    ).toBeVisible();
    await expect(
      canvas.getByRole("progressbar", { name: "Care plan progress" }),
    ).toHaveAttribute("aria-valuetext", "6 of 6 milestones resolved");
  },
};
