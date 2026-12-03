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
    milestones: { id: string; title: string; dueDate: string }[];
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
