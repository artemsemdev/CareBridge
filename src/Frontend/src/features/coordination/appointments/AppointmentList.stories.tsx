import type { Meta, StoryObj } from "@storybook/react-vite";
import { expect, fn, within } from "storybook/test";
import { AppointmentList } from "@/features/coordination/appointments/AppointmentList";
import {
  appointmentId,
  buildAppointment,
  sampleAppointments,
} from "@/features/coordination/testing/appointment-fixtures";
import { taskFixtureNow } from "@/features/coordination/testing/task-fixtures";
import { FailedRequest } from "../../../../.storybook/request-states";

const byStart = [...sampleAppointments].sort(
  (a, b) => Date.parse(a.scheduledAt) - Date.parse(b.scheduledAt),
);

const meta = {
  title: "Coordination/Appointments/List",
  component: AppointmentList,
  args: {
    appointments: byStart,
    now: Date.parse(taskFixtureNow),
    milestoneTitles: new Map([
      [
        "019ae0d4-0000-7000-a000-000000000002",
        "Cardiology or primary care follow-up appointment",
      ],
    ]),
    canWrite: true,
    onAction: fn(),
  },
} satisfies Meta<typeof AppointmentList>;

export default meta;
type Story = StoryObj<typeof meta>;

function item(canvasElement: HTMLElement, id: string) {
  const found = canvasElement.querySelector<HTMLElement>(
    `li[data-appointment-id="${id}"]`,
  );
  if (found === null) {
    // globalThis: this module's `Error` is the Error story.
    throw new globalThis.Error(`No appointment ${id}`);
  }
  return found;
}

/**
 * A case's appointments in start order: a completed lab draw, a booked home visit nobody completed (missed and
 * overdue, said in words with a critical badge and a bar, not colour alone), a booked follow-up for a care-plan
 * milestone, and a proposed specialist visit without a location yet. Each offers what its status allows.
 */
export const CaseAppointments: Story = {
  play: async ({ canvasElement, args, userEvent }) => {
    const missed = item(canvasElement, appointmentId(1));
    await expect(missed).toHaveTextContent(
      "Needs attention: Missed: nobody completed it, overdue by 2 h",
    );
    await expect(
      within(item(canvasElement, appointmentId(2))).queryAllByRole("button"),
    ).toHaveLength(0);
    await userEvent.click(
      within(item(canvasElement, appointmentId(4))).getByRole("button", {
        name: /^Book: Specialist visit on/,
      }),
    );
    await expect(args.onAction).toHaveBeenCalledWith(
      expect.objectContaining({ id: appointmentId(4) }),
      "book",
    );
  },
};

/** A no-show and a proposal whose start passed: both flagged, and the proposal can only be canceled now. */
export const Missed: Story = {
  args: {
    appointments: [
      buildAppointment(5, {
        status: "noShow",
        startsInMinutes: -60 * 26,
        missedAt: "2026-12-02T09:00:00.000Z",
        missedReason: "noShow",
      }),
      buildAppointment(6, { startsInMinutes: -30, type: "labWork" }),
    ],
  },
  play: async ({ canvasElement }) => {
    await expect(item(canvasElement, appointmentId(5))).toHaveTextContent(
      "Missed: the patient did not come",
    );
    await expect(item(canvasElement, appointmentId(6))).toHaveTextContent(
      "Its start has passed, so it cannot be booked",
    );
  },
};

/** Dr. Lee and Omar read the list: no actions. */
export const ReadOnly: Story = {
  args: { canWrite: false },
  play: async ({ canvas }) => {
    await expect(canvas.queryAllByRole("button")).toHaveLength(0);
  },
};

/** A case with no appointments says so. */
export const Empty: Story = {
  args: { appointments: [] },
  play: async ({ canvas }) => {
    await expect(
      canvas.getByRole("heading", { name: "No appointments" }),
    ).toBeVisible();
  },
};

/**
 * The appointments failed to load: the Appointments tab shows the request's problem details with "Try again" in the
 * list's place.
 */
export const Error: Story = {
  render: () => <FailedRequest onRetry={fn()} />,
  play: async ({ canvas }) => {
    await expect(canvas.getByRole("alert")).toHaveTextContent("(HTTP 503)");
    await expect(canvas.queryByRole("list")).not.toBeInTheDocument();
    await expect(
      canvas.getByRole("button", { name: "Try again" }),
    ).toBeVisible();
  },
};
