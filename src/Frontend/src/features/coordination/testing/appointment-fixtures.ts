// Test-only: synthetic appointments (ADR-010) for the Appointments tab's tests and stories, as the Coordination API
// returns them (`AppointmentResponse`). Times are relative to `taskFixtureNow`.
import {
  coraSubject,
  minutesFromNow,
  taskFixtureCaseId,
} from "@/features/coordination/testing/task-fixtures";
import type { AppointmentResponse } from "@/shared/api/generated/coordination";

/** The grace period after the start before a booked appointment is missed (`MissedGracePeriod`, 4 hours). */
export const missedGraceMinutes = 240;

/** A synthetic appointment id: `019ae1c0-0000-7000-8000-000000000042`. */
export function appointmentId(n: number): string {
  return `019ae1c0-0000-7000-8000-${String(n).padStart(12, "0")}`;
}

/**
 * An appointment as the API returns it: a proposed 30-minute follow-up of case 1 starting `startsInMinutes` after the
 * fixtures' clock. A booked one gets its `bookedAt` and `missedAfter`. Overrides replace any field.
 */
export function buildAppointment(
  n: number,
  {
    startsInMinutes = 60 * 24 * 2,
    ...overrides
  }: Partial<AppointmentResponse> & { startsInMinutes?: number } = {},
): AppointmentResponse {
  const scheduledAt = minutesFromNow(startsInMinutes);
  const status = overrides.status ?? "proposed";
  const booked = status !== "proposed" && status !== "canceled";
  return {
    id: appointmentId(n),
    caseId: taskFixtureCaseId,
    type: "followUp",
    status,
    scheduledAt,
    durationMinutes: 30,
    location: "Cardiology clinic, room 2",
    milestoneId: null,
    overdue: false,
    missedAfter: booked
      ? minutesFromNow(startsInMinutes + missedGraceMinutes)
      : null,
    missedAt: null,
    missedReason: null,
    proposedAt: minutesFromNow(-60 * 24),
    bookedAt: booked ? minutesFromNow(-60 * 20) : null,
    bookedBy: booked ? coraSubject : null,
    completedAt: null,
    completedBy: null,
    canceledAt: null,
    canceledBy: null,
    noShowAt: null,
    noShowBy: null,
    etag: '"1"',
    ...overrides,
  };
}

/**
 * A case's appointments in start order: a booked visit that was missed (it started 6 hours ago and nobody completed
 * it), a completed lab draw, a booked follow-up tomorrow for the care plan's cardiology milestone, and a proposed
 * specialist visit next week.
 */
export const sampleAppointments: readonly AppointmentResponse[] = [
  buildAppointment(1, {
    status: "booked",
    startsInMinutes: -360,
    overdue: true,
    missedAt: minutesFromNow(-120),
    missedReason: "notCompleted",
    location: "Home visit",
  }),
  buildAppointment(2, {
    status: "completed",
    type: "labWork",
    startsInMinutes: -60 * 24,
    completedAt: minutesFromNow(-60 * 23),
    completedBy: coraSubject,
    location: "Lab, ground floor",
  }),
  buildAppointment(3, {
    status: "booked",
    startsInMinutes: 60 * 24,
    milestoneId: "019ae0d4-0000-7000-a000-000000000002",
  }),
  buildAppointment(4, {
    type: "specialist",
    startsInMinutes: 60 * 24 * 7,
    durationMinutes: 45,
    location: "",
  }),
];
