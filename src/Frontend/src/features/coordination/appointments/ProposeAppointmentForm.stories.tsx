import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { ProposeAppointmentForm } from "@/features/coordination/appointments/ProposeAppointmentForm";
import { taskFixtureNow } from "@/features/coordination/testing/task-fixtures";
import { ApiError } from "@/shared/api";

const meta = {
  title: "Coordination/Appointments/Propose form",
  component: ProposeAppointmentForm,
  args: {
    milestones: [
      {
        id: "019ae0d4-0000-7000-a000-000000000002",
        title: "Cardiology or primary care follow-up appointment",
      },
      {
        id: "019ae0d4-0000-7000-a000-000000000003",
        title: "Daily weight log reviewed",
      },
    ],
    onSubmit: fn(() => Promise.resolve()),
    onCancel: fn(),
    now: new Date(taskFixtureNow),
  },
} satisfies Meta<typeof ProposeAppointmentForm>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A follow-up visit tomorrow at the same time (UTC), 30 minutes, for a care-plan milestone. */
export const Proposes: Story = {
  play: async ({ canvas, args, userEvent }) => {
    await userEvent.type(
      canvas.getByLabelText("Location (optional)"),
      "Cardiology clinic, room 2",
    );
    await userEvent.selectOptions(
      canvas.getByLabelText("Care-plan milestone (optional)"),
      "Cardiology or primary care follow-up appointment",
    );
    await userEvent.click(
      canvas.getByRole("button", { name: "Propose appointment" }),
    );
    await expect(args.onSubmit).toHaveBeenCalledWith({
      type: "followUp",
      scheduledAt: "2026-12-04T10:00:00.000Z",
      durationMinutes: 30,
      location: "Cardiology clinic, room 2",
      milestoneId: "019ae0d4-0000-7000-a000-000000000002",
    });
  },
};

/** Each rule is checked before the request: a start in the past, a duration out of range. The first wrong field gets the focus. */
export const Validation: Story = {
  play: async ({ canvas, args, userEvent }) => {
    const start = canvas.getByLabelText("Starts at (UTC)");
    await userEvent.clear(start);
    await userEvent.type(start, "2026-12-02T10:00");
    const duration = canvas.getByLabelText("Duration (minutes)");
    await userEvent.clear(duration);
    await userEvent.type(duration, "2");
    await userEvent.click(
      canvas.getByRole("button", { name: "Propose appointment" }),
    );
    await expect(start).toHaveAccessibleDescription(
      /^The start must be in the future\./,
    );
    await expect(start).toHaveFocus();
    await expect(duration).toHaveAttribute("aria-invalid", "true");
    await expect(args.onSubmit).not.toHaveBeenCalled();
  },
};

/** The API's field errors land on their fields; anything else shows above the button. */
export const ApiRefusal: Story = {
  args: {
    onSubmit: fn(() =>
      Promise.reject(
        new ApiError({
          status: 400,
          title: "One or more validation errors occurred.",
          errors: {
            location: ["The location is at most 200 characters."],
            "": ["The request could not be processed."],
          },
        }),
      ),
    ),
  },
  play: async ({ canvas, userEvent }) => {
    await userEvent.click(
      canvas.getByRole("button", { name: "Propose appointment" }),
    );
    await expect(
      canvas.getByLabelText("Location (optional)"),
    ).toHaveAccessibleDescription(/^The location is at most 200 characters\./);
    await expect(
      canvas.getByText("The request could not be processed."),
    ).toBeVisible();
  },
};

/** A case without open milestones: the milestone choice is disabled and says why. */
export const NoMilestones: Story = {
  args: { milestones: [] },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByLabelText("Care-plan milestone (optional)"),
    ).toBeDisabled();
    await expect(
      canvas.getByText("The case has no open milestones."),
    ).toBeVisible();
  },
};
