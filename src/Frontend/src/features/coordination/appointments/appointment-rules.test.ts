import { describe, expect, it } from "vitest";
import type { AppointmentAction } from "@/features/coordination/api/appointments";
import {
  appointmentAttention,
  appointmentTransitions,
  appointmentTypes,
  availableAppointmentActions,
  blockedAppointmentAction,
  relativeStart,
} from "@/features/coordination/appointments/appointment-rules";
import {
  emptyProposeAppointmentForm,
  proposeAppointmentSchema,
} from "@/features/coordination/appointments/propose-appointment-schema";
import { taskDueState } from "@/features/coordination/components/due";
import {
  formatSpan,
  formatUtcTime,
  parseUtcInputValue,
} from "@/features/coordination/components/format";
import { buildAppointment } from "@/features/coordination/testing/appointment-fixtures";
import { taskFixtureNow } from "@/features/coordination/testing/task-fixtures";
import type {
  AppointmentStatus,
  components,
} from "@/shared/api/generated/coordination";

// The appointment rules the screens apply, held to the coordination README ("Appointments"), and the form's checks.

const now = Date.parse(taskFixtureNow);
const everyType = {
  followUp: true,
  labWork: true,
  specialist: true,
} satisfies Record<components["schemas"]["AppointmentType"], true>;

describe("the appointment state machine", () => {
  it("offers every type of the API", () => {
    expect([...appointmentTypes].sort()).toEqual(Object.keys(everyType).sort());
  });

  it.each<[AppointmentAction, AppointmentStatus[]]>([
    ["book", ["proposed"]],
    ["complete", ["booked"]],
    ["markNoShow", ["booked"]],
    ["cancel", ["proposed", "booked"]],
  ])("%s leaves %j", (action, from) => {
    expect(appointmentTransitions[action]).toEqual(from);
  });

  it("closes completed, canceled and no-show appointments", () => {
    for (const status of ["completed", "canceled", "noShow"] as const) {
      expect(
        availableAppointmentActions(buildAppointment(1, { status })),
      ).toEqual([]);
    }
  });
});

describe("blockedAppointmentAction", () => {
  it("refuses to book a proposal whose start has passed", () => {
    const past = buildAppointment(1, { startsInMinutes: -5 });
    expect(blockedAppointmentAction(past, "book", now)).toMatch(
      /^Its start has passed/,
    );
    expect(
      blockedAppointmentAction(buildAppointment(2), "book", now),
    ).toBeUndefined();
  });

  it("marks a no-show only once the appointment has started", () => {
    const tomorrow = buildAppointment(1, {
      status: "booked",
      startsInMinutes: 60 * 24,
    });
    expect(blockedAppointmentAction(tomorrow, "markNoShow", now)).toBe(
      "It has not started yet.",
    );
    const started = buildAppointment(2, {
      status: "booked",
      startsInMinutes: -10,
    });
    expect(
      blockedAppointmentAction(started, "markNoShow", now),
    ).toBeUndefined();
  });
});

describe("appointmentAttention", () => {
  it("flags a booked appointment past its grace period, a no-show and a past proposal", () => {
    expect(
      appointmentAttention(
        buildAppointment(1, {
          status: "booked",
          startsInMinutes: -360,
          overdue: true,
        }),
        now,
      ),
    ).toEqual({
      kind: "overdue",
      text: "Missed: nobody completed it, overdue by 2 h",
    });
    expect(
      appointmentAttention(buildAppointment(2, { status: "noShow" }), now)
        ?.kind,
    ).toBe("missed");
    expect(
      appointmentAttention(buildAppointment(3, { startsInMinutes: -1 }), now)
        ?.kind,
    ).toBe("unbooked");
    expect(appointmentAttention(buildAppointment(4), now)).toBeUndefined();
  });

  it("says when it starts relative to now", () => {
    expect(relativeStart("2026-12-05T10:00:00Z", now)).toBe("in 2 days");
    expect(relativeStart("2026-12-03T07:00:00Z", now)).toBe("3 h ago");
  });
});

describe("proposeAppointmentSchema", () => {
  const at = new Date(taskFixtureNow);
  const schema = proposeAppointmentSchema(at);

  it("starts tomorrow at the same time, for 30 minutes", () => {
    expect(emptyProposeAppointmentForm(at)).toEqual({
      type: "followUp",
      scheduledAt: "2026-12-04T10:00",
      durationMinutes: "30",
      location: "",
      milestoneId: "",
    });
  });

  it("submits the request's values", () => {
    expect(
      schema.parse({
        type: "specialist",
        scheduledAt: "2026-12-10T08:30",
        durationMinutes: " 45 ",
        location: "  Clinic B ",
        milestoneId: "m-1",
      }),
    ).toEqual({
      type: "specialist",
      scheduledAt: "2026-12-10T08:30:00.000Z",
      durationMinutes: 45,
      location: "Clinic B",
      milestoneId: "m-1",
    });
  });

  it.each([
    [{ type: "dentist" }, "type", "Choose the kind of appointment."],
    [{ scheduledAt: "" }, "scheduledAt", "Enter when it starts."],
    [
      { scheduledAt: "2026-12-03T10:00" },
      "scheduledAt",
      "The start must be in the future.",
    ],
    [
      { scheduledAt: "2027-12-04T10:01" },
      "scheduledAt",
      "The start is at most 365 days ahead.",
    ],
    [{ durationMinutes: "4" }, "durationMinutes", /^The duration is 5 to 480/],
    [{ durationMinutes: "481" }, "durationMinutes", /^The duration/],
    [{ durationMinutes: "30.5" }, "durationMinutes", /^The duration/],
    [
      { location: "x".repeat(201) },
      "location",
      "The location is at most 200 characters.",
    ],
  ])("refuses %j", (change, path, message) => {
    const result = schema.safeParse({
      ...emptyProposeAppointmentForm(at),
      ...change,
    });
    expect(result.success).toBe(false);
    const issue = result.error?.issues.find(
      (candidate) => candidate.path[0] === path,
    );
    expect(issue?.message).toMatch(message);
  });
});

describe("the coordination screens' times", () => {
  it("formats spans and UTC times", () => {
    expect(formatSpan(30_000)).toBe("1 min");
    expect(formatSpan(-45 * 60_000)).toBe("45 min");
    expect(formatSpan(3 * 3_600_000)).toBe("3 h");
    expect(formatSpan(50 * 3_600_000)).toBe("2 days");
    expect(formatUtcTime("2026-12-03T08:00:00Z")).toBe("3 Dec 2026, 08:00 UTC");
    expect(formatUtcTime("soon")).toBe("soon");
    expect(parseUtcInputValue("2026-12-03T08:00")).toBe(
      Date.parse("2026-12-03T08:00:00Z"),
    );
    expect(parseUtcInputValue("tomorrow")).toBeNaN();
  });

  it("tells a task's SLA state", () => {
    const task = (dueAt: string, status = "open" as const) => ({
      dueAt,
      status,
      overdue: false,
    });
    expect(taskDueState(task("2026-12-03T09:00:00Z"), now)).toEqual({
      kind: "overdue",
      text: "Overdue by 1 h",
    });
    expect(taskDueState(task("2026-12-03T12:00:00Z"), now)).toEqual({
      kind: "dueSoon",
      text: "Due in 2 h",
    });
    expect(taskDueState(task("2026-12-05T12:00:00Z"), now).kind).toBe("due");
    expect(
      taskDueState(
        { dueAt: "2026-12-03T09:00:00Z", status: "completed", overdue: false },
        now,
      ).kind,
    ).toBe("closed");
  });
});
