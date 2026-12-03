import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { CaseIntakeForm } from "@/features/care-management/intake/CaseIntakeForm";
import { ApiError } from "@/shared/api";

const meta = {
  title: "Care Management/Case intake form",
  component: CaseIntakeForm,
  args: {
    onSubmit: fn(() => Promise.resolve()),
    onCancel: fn(),
    // A fixed "today", so the date limits do not change from day to day.
    today: new Date(2026, 11, 3),
  },
  render: (args) => (
    <div className="max-w-md">
      <CaseIntakeForm {...args} />
    </div>
  ),
} satisfies Meta<typeof CaseIntakeForm>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A valid intake is normalized as the API normalizes it, then submitted. */
export const Submit: Story = {
  play: async ({ canvas, userEvent, args }) => {
    await userEvent.type(
      canvas.getByLabelText("Patient reference"),
      "pt-000123",
    );
    await userEvent.type(canvas.getByLabelText("Primary diagnosis"), "i509");
    await userEvent.type(canvas.getByLabelText("Discharge date"), "2026-11-28");
    await userEvent.click(canvas.getByRole("button", { name: "Open case" }));
    await expect(args.onSubmit).toHaveBeenCalledWith({
      patientRef: "PT-000123",
      primaryDiagnosis: "I50.9",
      dischargeDate: "2026-11-28",
    });
  },
};

/** Submitting an empty form: every field says what it needs, and the first one gets the focus. */
export const RequiredFields: Story = {
  play: async ({ canvas, userEvent, args }) => {
    await userEvent.click(canvas.getByRole("button", { name: "Open case" }));
    await expect(
      await canvas.findByText("A patient reference is required."),
    ).toBeVisible();
    await expect(
      canvas.getByText("A diagnosis code is required."),
    ).toBeVisible();
    await expect(
      canvas.getByText("A discharge date is required."),
    ).toBeVisible();
    await expect(canvas.getByLabelText("Patient reference")).toHaveFocus();
    await expect(args.onSubmit).not.toHaveBeenCalled();
  },
};

/** The API refuses a field: its message appears on that field; a problem for no field appears above the buttons. */
export const ServerErrors: Story = {
  args: {
    onSubmit: fn(() =>
      Promise.reject(
        new ApiError({
          status: 400,
          title: "One or more validation errors occurred.",
          errors: {
            primaryDiagnosis: ["The diagnosis is not accepted."],
            "": ["The request could not be processed."],
          },
        }),
      ),
    ),
  },
  play: async ({ canvas, userEvent }) => {
    await userEvent.type(
      canvas.getByLabelText("Patient reference"),
      "PT-000123",
    );
    await userEvent.type(canvas.getByLabelText("Primary diagnosis"), "I50.9");
    await userEvent.type(canvas.getByLabelText("Discharge date"), "2026-11-28");
    await userEvent.click(canvas.getByRole("button", { name: "Open case" }));
    await expect(
      await canvas.findByText("The diagnosis is not accepted."),
    ).toBeVisible();
    await expect(canvas.getByLabelText("Primary diagnosis")).toHaveFocus();
    await expect(canvas.getByRole("alert")).toHaveTextContent(
      "The request could not be processed.",
    );
  },
};
