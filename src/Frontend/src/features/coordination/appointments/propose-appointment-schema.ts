import * as z from "zod/mini";
import { appointmentTypes } from "@/features/coordination/appointments/appointment-rules";
import {
  parseUtcInputValue,
  toUtcInputValue,
} from "@/features/coordination/components/format";
import type {
  AppointmentType,
  CreateAppointmentRequest,
} from "@/shared/api/generated/coordination";

/**
 * The client-side rules of the propose-appointment form (`POST /v1/appointments`, `CreateAppointmentRequest`), as the
 * coordination README states them ("Appointments"): a type, a start after now and at most 365 days ahead, 5 to 480
 * minutes (30 by default), a location of at most 200 characters, and optionally the care-plan milestone it fulfils.
 * The API checks again, and its field errors land on the same fields.
 */

/** The form's fields: `CreateAppointmentRequest`'s properties, which the API's field errors name. */
export const proposeAppointmentFields = [
  "type",
  "scheduledAt",
  "durationMinutes",
  "location",
  "milestoneId",
] as const satisfies readonly (keyof CreateAppointmentRequest)[];

export type ProposeAppointmentField = (typeof proposeAppointmentFields)[number];

export const minDurationMinutes = 5;
export const maxDurationMinutes = 480;
export const defaultDurationMinutes = 30;
export const maxLocationLength = 200;
export const maxDaysAhead = 365;

const day = 24 * 60 * 60 * 1000;

export const proposeAppointmentMessages = {
  typeRequired: "Choose the kind of appointment.",
  startRequired: "Enter when it starts.",
  startPast: "The start must be in the future.",
  startTooFar: `The start is at most ${String(maxDaysAhead)} days ahead.`,
  duration: `The duration is ${String(minDurationMinutes)} to ${String(maxDurationMinutes)} minutes, in whole minutes.`,
  locationTooLong: `The location is at most ${String(maxLocationLength)} characters.`,
} as const;

/** What the form holds: strings, as the inputs give them. */
export interface ProposeAppointmentFormValues {
  type: string;
  scheduledAt: string;
  durationMinutes: string;
  location: string;
  milestoneId: string;
}

/** What the form submits: the request without the case, which the tab adds. */
export type ProposeAppointmentFormOutput = Omit<
  CreateAppointmentRequest,
  "caseId"
>;

/** A new form at `now`: a follow-up visit tomorrow at the same time (UTC), for 30 minutes. */
export function emptyProposeAppointmentForm(
  now: Date,
): ProposeAppointmentFormValues {
  const tomorrow = new Date(now.getTime() + day);
  tomorrow.setUTCSeconds(0, 0);
  return {
    type: "followUp",
    scheduledAt: toUtcInputValue(tomorrow),
    durationMinutes: String(defaultDurationMinutes),
    location: "",
    milestoneId: "",
  };
}

/** The earliest and latest start the API accepts at `now`, as `datetime-local` values in UTC. */
export function scheduledAtBounds(now: Date): { min: string; max: string } {
  return {
    min: toUtcInputValue(now),
    max: toUtcInputValue(new Date(now.getTime() + maxDaysAhead * day)),
  };
}

/** The form's schema at `now`. */
export function proposeAppointmentSchema(now: Date) {
  return z.pipe(
    z
      .object({
        type: z.string(),
        scheduledAt: z.string(),
        durationMinutes: z.string(),
        location: z.string(),
        milestoneId: z.string(),
      })
      .check(
        z.superRefine((form, context) => {
          const issue = (path: ProposeAppointmentField, message: string) => {
            context.addIssue({ code: "custom", path: [path], message });
          };
          if (!(appointmentTypes as readonly string[]).includes(form.type)) {
            issue("type", proposeAppointmentMessages.typeRequired);
          }
          const start = parseUtcInputValue(form.scheduledAt.trim());
          if (form.scheduledAt.trim() === "" || Number.isNaN(start)) {
            issue("scheduledAt", proposeAppointmentMessages.startRequired);
          } else if (start <= now.getTime()) {
            issue("scheduledAt", proposeAppointmentMessages.startPast);
          } else if (start > now.getTime() + maxDaysAhead * day) {
            issue("scheduledAt", proposeAppointmentMessages.startTooFar);
          }
          const duration = form.durationMinutes.trim();
          const minutes = Number(duration);
          if (
            !/^\d+$/.test(duration) ||
            minutes < minDurationMinutes ||
            minutes > maxDurationMinutes
          ) {
            issue("durationMinutes", proposeAppointmentMessages.duration);
          }
          if (form.location.trim().length > maxLocationLength) {
            issue("location", proposeAppointmentMessages.locationTooLong);
          }
        }),
      ),
    z.transform((form): ProposeAppointmentFormOutput => ({
      type: form.type as AppointmentType,
      scheduledAt: new Date(
        parseUtcInputValue(form.scheduledAt.trim()),
      ).toISOString(),
      durationMinutes: Number(form.durationMinutes.trim()),
      location: form.location.trim(),
      milestoneId: form.milestoneId === "" ? null : form.milestoneId,
    })),
  );
}
