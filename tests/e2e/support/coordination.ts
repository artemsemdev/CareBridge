import { randomUUID } from "node:crypto";
import { expect } from "@playwright/test";
import type { Seed } from "./seed.ts";

/** A care task as the Coordination API lists it, with the fields the tests read. */
export interface SeededTask {
  id: string;
  caseId: string;
  title: string;
  status: string;
  assigneeId: string | null;
}

/**
 * Waits until the case has `count` tasks, as the alert-to-task policy creates them after an alert (asynchronously),
 * and returns them. It asks the API every 2 seconds rather than reloading a page: every persona's requests share one
 * rate limit at the BFF (300 a minute), and the tests run in parallel.
 */
export async function waitForTasks(
  seed: Seed,
  caseId: string,
  count: number,
): Promise<SeededTask[]> {
  let tasks: SeededTask[] = [];
  await expect
    .poll(
      async () => {
        const response = await seed.api.get(
          `/api/coordination/v1/tasks?caseId=${caseId}`,
        );
        expect(response.status(), await response.text()).toBe(200);
        tasks = ((await response.json()) as { items: SeededTask[] }).items;
        return tasks.length;
      },
      { timeout: 60_000, intervals: [2_000] },
    )
    .toBe(count);
  return tasks;
}

/** What a test reads of an appointment (`AppointmentResponse` in contracts/openapi/coordination.v1.json). */
export interface SeededAppointment {
  id: string;
  caseId: string;
  status: string;
  scheduledAt: string;
  location: string | null;
  /** The appointment's version, also its `ETag` header: the `If-Match` of its commands. */
  etag: string;
}

/**
 * Proposes a follow-up visit through the BFF as the seed's persona (`POST /api/coordination/v1/appointments`,
 * `coordination.write`), starting `startsInSeconds` from now: the API takes any start in the future, the form only
 * whole minutes. Appointments are never deleted (the API has no delete); the case is the test's own.
 */
export async function proposeAppointment(
  seed: Seed,
  caseId: string,
  appointment: { startsInSeconds: number; location: string },
): Promise<SeededAppointment> {
  const response = await seed.api.post("/api/coordination/v1/appointments", {
    data: {
      caseId,
      type: "followUp",
      scheduledAt: new Date(
        Date.now() + appointment.startsInSeconds * 1000,
      ).toISOString(),
      durationMinutes: 30,
      location: appointment.location,
    },
    headers: { "Idempotency-Key": randomUUID() },
  });
  expect(response.status(), await response.text()).toBe(201);
  return (await response.json()) as SeededAppointment;
}

/** Books a proposed appointment (`POST /api/coordination/v1/appointments/{id}:book`, with its ETag). */
export async function bookAppointment(
  seed: Seed,
  appointment: SeededAppointment,
): Promise<SeededAppointment> {
  const response = await seed.api.post(
    `/api/coordination/v1/appointments/${appointment.id}:book`,
    { headers: { "If-Match": appointment.etag } },
  );
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as SeededAppointment;
}
