import type { CaseOutcome } from "@/shared/api/generated/care-management";

/** How a closed case ended: the API's `CaseOutcome` values, without `null`. */
export type ClosingOutcome = NonNullable<CaseOutcome>;

/**
 * Every closing outcome, in the order the close dialog offers them (`contracts/openapi/care-management.v1.json`);
 * `case-actions.test.ts` fails when the API adds or removes one.
 */
export const caseOutcomes = [
  "goalsMet",
  "patientDeclined",
  "careTransferred",
  "lostToFollowUp",
  "administrativeClosure",
] as const satisfies readonly ClosingOutcome[];

export const caseOutcomeLabels: Record<ClosingOutcome, string> = {
  goalsMet: "Goals met",
  patientDeclined: "Patient declined",
  careTransferred: "Care transferred",
  lostToFollowUp: "Lost to follow-up",
  administrativeClosure: "Administrative closure",
};

/** `true` for one of `caseOutcomes`: narrows the value of the close dialog's `<select>`. */
export function isClosingOutcome(value: string): value is ClosingOutcome {
  return (caseOutcomes as readonly string[]).includes(value);
}
