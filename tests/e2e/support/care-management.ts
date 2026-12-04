import { randomInt, randomUUID } from "node:crypto";
import { expect } from "@playwright/test";
import type { CaseIntake } from "./pages/cases-page.ts";
import type { Seed } from "./seed.ts";

/** A synthetic patient reference no other test uses: `PT-1` and nine random digits (the demo seed uses PT-9000xx). */
export function uniquePatientRef(): string {
  return `PT-1${randomInt(0, 1_000_000_000).toString().padStart(9, "0")}`;
}

/** The ISO date some days before today, in UTC like the API's clock and the browser's (playwright.config.ts). */
export function daysAgo(days: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - days);
  return date.toISOString().slice(0, 10);
}

/** What a test reads of a case the API opened (`CaseResponse` in contracts/openapi/care-management.v1.json). */
export interface OpenedCase {
  id: string;
  patientRef: string;
  carePlan: {
    templateCode: string;
    milestones: { id: string; code: string; title: string; dueDate: string }[];
  };
}

/** The milestone of the case's plan that falls due first: the one the Care plan tab lists first. */
export function firstMilestone(
  opened: OpenedCase,
): OpenedCase["carePlan"]["milestones"][number] {
  const [first] = opened.carePlan.milestones.toSorted((a, b) =>
    a.dueDate.localeCompare(b.dueDate),
  );
  if (first === undefined) {
    throw new Error(`The care plan of case ${opened.id} has no milestones.`);
  }
  return first;
}

/** The milestone of the case's plan with this template code (`follow-up-call-48h`). */
export function milestoneByCode(
  opened: OpenedCase,
  code: string,
): OpenedCase["carePlan"]["milestones"][number] {
  const found = opened.carePlan.milestones.find(
    (milestone) => milestone.code === code,
  );
  if (found === undefined) {
    throw new Error(
      `The care plan of case ${opened.id} has no milestone ${code}.`,
    );
  }
  return found;
}

/** A milestone's status as the API returns it (`MilestoneStatus` in contracts/openapi/care-management.v1.json). */
export type MilestoneStatus =
  "pending" | "due" | "completed" | "skipped" | "missed";

/**
 * Waits until a milestone of the case's plan has this status (`GET /api/care-management/v1/cases/{id}/care-plan`,
 * `careplans.read`): the milestone scheduler and the late completion from coordination's task-completed change it
 * asynchronously. Asks every 2 seconds, within the BFF's rate limit.
 */
export async function waitForMilestoneStatus(
  seed: Seed,
  caseId: string,
  milestoneId: string,
  status: MilestoneStatus,
): Promise<void> {
  await expect
    .poll(
      async () => {
        const response = await seed.api.get(
          `/api/care-management/v1/cases/${caseId}/care-plan`,
        );
        expect(response.status(), await response.text()).toBe(200);
        const plan = (await response.json()) as {
          milestones: { id: string; status: MilestoneStatus }[];
        };
        return plan.milestones.find((milestone) => milestone.id === milestoneId)
          ?.status;
      },
      {
        message: `milestone ${milestoneId} of case ${caseId} is ${status}`,
        timeout: 60_000,
        intervals: [2_000],
      },
    )
    .toBe(status);
}

/**
 * Opens a case through the BFF as the seed's persona (`POST /api/care-management/v1/cases`, `cases.write`): a heart
 * failure case discharged yesterday with a unique reference, unless `intake` says otherwise. The API activates its
 * care plan in the same call. Cases are never deleted (the API has no delete); their references are unique.
 */
export async function openCase(
  seed: Seed,
  intake: Partial<CaseIntake> = {},
): Promise<OpenedCase> {
  const response = await seed.api.post("/api/care-management/v1/cases", {
    data: {
      patientRef: uniquePatientRef(),
      primaryDiagnosis: "I50.9",
      dischargeDate: daysAgo(1),
      ...intake,
    },
    headers: { "Idempotency-Key": randomUUID() },
  });
  expect(response.status(), await response.text()).toBe(201);
  return (await response.json()) as OpenedCase;
}
