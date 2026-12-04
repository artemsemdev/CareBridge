import type { AppointmentAction } from "@/features/coordination/api/appointments";
import {
  formatSpan,
  formatUtcTime,
} from "@/features/coordination/components/format";
import type {
  AppointmentResponse,
  AppointmentStatus,
  AppointmentType,
} from "@/shared/api/generated/coordination";

/**
 * The appointment's rules as the screens apply them, written from the coordination README ("Appointments"): the
 * statuses each action leaves from, the start that must still be ahead to book, and what makes one missed or overdue.
 * The API checks them again (`409`); `appointment-rules.test.ts` holds them to the README.
 */

export const appointmentTypes = [
  "followUp",
  "labWork",
  "specialist",
] as const satisfies readonly AppointmentType[];

export const appointmentTypeLabels: Record<AppointmentType, string> = {
  followUp: "Follow-up visit",
  labWork: "Lab work",
  specialist: "Specialist visit",
};

export const appointmentStatusLabels: Record<AppointmentStatus, string> = {
  proposed: "Proposed",
  booked: "Booked",
  completed: "Completed",
  canceled: "Canceled",
  noShow: "No-show",
};

/** "Follow-up visit on 4 Dec 2026, 10:00 UTC": how the buttons, toasts and notices name an appointment. */
export function appointmentName(appointment: AppointmentResponse): string {
  return `${appointmentTypeLabels[appointment.type]} on ${formatUtcTime(appointment.scheduledAt)}`;
}

/** The README's state machine: the statuses each action leaves from. */
export const appointmentTransitions: Record<
  AppointmentAction,
  readonly AppointmentStatus[]
> = {
  book: ["proposed"],
  complete: ["booked"],
  markNoShow: ["booked"],
  cancel: ["proposed", "booked"],
};

/** The actions in the order the list offers them: the one that moves the appointment on first. */
export const appointmentActionOrder: readonly AppointmentAction[] = [
  "book",
  "complete",
  "markNoShow",
  "cancel",
];

export const appointmentActionLabels: Record<AppointmentAction, string> = {
  book: "Book",
  complete: "Complete",
  markNoShow: "Mark no-show",
  cancel: "Cancel appointment",
};

/** The toast after a change. */
export const appointmentActionDone: Record<AppointmentAction, string> = {
  book: "Appointment booked",
  complete: "Appointment completed",
  markNoShow: "Marked a no-show",
  cancel: "Appointment canceled",
};

/** The actions the appointment's status allows, in the list's order. */
export function availableAppointmentActions(
  appointment: AppointmentResponse,
): AppointmentAction[] {
  return appointmentActionOrder.filter((action) =>
    appointmentTransitions[action].includes(appointment.status),
  );
}

/**
 * Why an action the status allows cannot be taken now, or `undefined`: a proposal whose start has passed cannot be
 * booked (`appointment.start-in-the-past`), and a booked appointment is a no-show only once its start has passed.
 */
export function blockedAppointmentAction(
  appointment: AppointmentResponse,
  action: AppointmentAction,
  now: number,
): string | undefined {
  const started = Date.parse(appointment.scheduledAt) <= now;
  if (action === "book" && started) {
    return "Its start has passed, so it cannot be booked: cancel it and propose a new time.";
  }
  if (action === "markNoShow" && !started) {
    return "It has not started yet.";
  }
  return undefined;
}

/** How an appointment stands for the people working the case: what the list highlights. */
export type AppointmentAttention =
  | { kind: "overdue"; text: string }
  | { kind: "missed"; text: string }
  | { kind: "unbooked"; text: string }
  | undefined;

/**
 * What needs attention: a booked appointment past its grace period with nobody completing it (`overdue`, the API's
 * flag), a no-show, or a proposal whose start has passed (it can only be canceled now).
 */
export function appointmentAttention(
  appointment: AppointmentResponse,
  now: number,
): AppointmentAttention {
  if (appointment.status === "booked" && appointment.overdue) {
    const since = Date.parse(
      appointment.missedAfter ?? appointment.scheduledAt,
    );
    return {
      kind: "overdue",
      text: `Missed: nobody completed it, overdue by ${formatSpan(now - since)}`,
    };
  }
  if (appointment.status === "noShow") {
    return { kind: "missed", text: "Missed: the patient did not come" };
  }
  if (
    appointment.status === "proposed" &&
    Date.parse(appointment.scheduledAt) <= now
  ) {
    return {
      kind: "unbooked",
      text: "Never booked, and its start has passed",
    };
  }
  return undefined;
}

/** "In 2 days", "3 h ago": the start relative to `now`. */
export function relativeStart(scheduledAt: string, now: number): string {
  const delta = Date.parse(scheduledAt) - now;
  return delta >= 0 ? `in ${formatSpan(delta)}` : `${formatSpan(delta)} ago`;
}
