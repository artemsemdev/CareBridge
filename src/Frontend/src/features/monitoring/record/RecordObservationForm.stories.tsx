import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn } from "storybook/test";
import { recordObservationMessages } from "@/features/monitoring/record/record-observation-schema";
import { RecordObservationForm } from "@/features/monitoring/record/RecordObservationForm";
import {
  catalogType,
  fixtureNow,
  observationCatalog,
} from "@/features/monitoring/testing/observation-fixtures";
import { ApiError } from "@/shared/api";

const meta = {
  title: "Monitoring/Record observation form",
  component: RecordObservationForm,
  args: {
    types: observationCatalog,
    onSubmit: fn(() => Promise.resolve()),
    // A fixed "now", so the default time and its limits do not change from day to day.
    now: new Date(fixtureNow),
  },
  render: (args) => (
    <div className="max-w-sm">
      <RecordObservationForm {...args} />
    </div>
  ),
} satisfies Meta<typeof RecordObservationForm>;

export default meta;
type Story = StoryObj<typeof meta>;

/** Choosing a type shows its UCUM unit next to the value and its plausible range in the hint; the time is now. */
export const UnitHint: Story = {
  play: async ({ canvas, userEvent }) => {
    const value = canvas.getByLabelText("Value");
    await expect(value).toHaveAccessibleDescription(
      "Choose the measurement first: its unit and plausible range follow.",
    );
    await expect(canvas.getByLabelText("Taken at (UTC)")).toHaveValue(
      "2026-12-03T10:00",
    );
    await userEvent.selectOptions(
      canvas.getByLabelText("Measurement"),
      "Systolic blood pressure",
    );
    await expect(value).toHaveAccessibleDescription(
      "In mm[Hg] (UCUM), from 40 to 300, with at most 2 decimal places.",
    );
    await expect(canvas.getByText("mm[Hg]")).toBeVisible();
  },
};

/** A valid reading is submitted with the value as a number and the time in UTC. */
export const Submit: Story = {
  play: async ({ canvas, userEvent, args }) => {
    await userEvent.selectOptions(
      canvas.getByLabelText("Measurement"),
      "Body temperature",
    );
    await userEvent.type(canvas.getByLabelText("Value"), "38.7");
    await userEvent.click(
      canvas.getByRole("button", { name: "Record reading" }),
    );
    await expect(args.onSubmit).toHaveBeenCalledWith({
      code: "8310-5",
      value: 38.7,
      effectiveAt: "2026-12-03T10:00:00.000Z",
    });
  },
};

/** Out of the plausible range and too many decimals: the field says so, and nothing is sent. */
export const ClientValidation: Story = {
  play: async ({ canvas, userEvent, args }) => {
    await userEvent.selectOptions(
      canvas.getByLabelText("Measurement"),
      "Heart rate",
    );
    const value = canvas.getByLabelText("Value");
    await userEvent.type(value, "350");
    await userEvent.click(
      canvas.getByRole("button", { name: "Record reading" }),
    );
    await expect(
      await canvas.findByText(
        recordObservationMessages.valueImplausible(catalogType("8867-4")),
      ),
    ).toBeVisible();
    await expect(value).toHaveFocus();
    await userEvent.clear(value);
    await userEvent.type(value, "72.125");
    await userEvent.tab();
    await expect(
      await canvas.findByText(recordObservationMessages.valueDecimals),
    ).toBeVisible();
    await expect(args.onSubmit).not.toHaveBeenCalled();
  },
};

/** The API refuses a field: its message appears on that field; a problem for no form field appears above the button. */
export const ServerErrors: Story = {
  args: {
    onSubmit: fn(() =>
      Promise.reject(
        new ApiError({
          status: 400,
          title: "One or more validation errors occurred.",
          errors: {
            effectiveAt: [
              "The effective time cannot be more than 365 days ago.",
            ],
            unit: ["Heart rate is recorded in /min (UCUM, case-sensitive)."],
          },
        }),
      ),
    ),
  },
  play: async ({ canvas, userEvent }) => {
    await userEvent.selectOptions(
      canvas.getByLabelText("Measurement"),
      "Heart rate",
    );
    await userEvent.type(canvas.getByLabelText("Value"), "72");
    await userEvent.click(
      canvas.getByRole("button", { name: "Record reading" }),
    );
    await expect(
      await canvas.findByText(
        "The effective time cannot be more than 365 days ago.",
      ),
    ).toBeVisible();
    await expect(canvas.getByLabelText("Taken at (UTC)")).toHaveFocus();
    await expect(canvas.getByRole("alert")).toHaveTextContent(
      "Heart rate is recorded in /min (UCUM, case-sensitive).",
    );
  },
};
