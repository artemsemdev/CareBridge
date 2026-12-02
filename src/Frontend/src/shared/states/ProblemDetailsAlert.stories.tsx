import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, within } from "storybook/test";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

const meta = {
  title: "States/Problem details",
  component: ProblemDetailsAlert,
  args: {
    problem: {
      type: "https://tools.ietf.org/html/rfc9110#section-15.5.1",
      title: "One or more validation errors occurred.",
      status: 400,
      traceId: "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
      errors: {
        dischargeDate: ["The discharge date cannot be in the future."],
        primaryDiagnosis: ["Enter a primary diagnosis.", "Use an ICD-10 code."],
      },
    },
  },
} satisfies Meta<typeof ProblemDetailsAlert>;

export default meta;
type Story = StoryObj<typeof meta>;

/** A 400 from ASP.NET Core validation: one line per field. */
export const ValidationProblem: Story = {
  tags: ["visual"],
  play: async ({ canvas }) => {
    const alert = canvas.getByRole("alert");
    await expect(alert).toHaveTextContent("(HTTP 400)");
    const errors = within(alert).getByRole("list", {
      name: "Validation errors",
    });
    await expect(within(errors).getAllByRole("listitem")).toHaveLength(2);
    await expect(alert).toHaveTextContent(
      "primaryDiagnosis: Enter a primary diagnosis. Use an ICD-10 code.",
    );
  },
};

/** A server-side failure with a detail and a way to retry. */
export const ServerProblem: Story = {
  tags: ["visual"],
  args: {
    problem: {
      title: "Service unavailable",
      status: 503,
      detail: "The care management service did not answer in time.",
      traceId: "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
    },
    action: (
      <Button variant="outline" size="sm">
        Try again
      </Button>
    ),
  },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent(
      "The care management service did not answer in time.",
    );
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};

/** Only the members every problem has: the title falls back to a generic one. */
export const Minimal: Story = {
  args: { problem: { status: 500 } },
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent(
      "Something went wrong (HTTP 500)",
    );
  },
};
