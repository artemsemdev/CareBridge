import type { CaseAction } from "@/features/care-management/api/case-transitions";
import type {
  CarePlanSummary,
  CaseStatus,
} from "@/shared/api/generated/care-management";

/**
 * The status changes each status allows, in the order the Overview offers them: the case state machine of
 * `src/Contexts/CareManagement/README.md` ("Case"), without `Activate`, which intake does. Closed and Readmitted are
 * terminal. The API refuses any other change with `409`; `case-actions.test.ts` checks this table against the README's.
 */
export const caseActionsByStatus: Record<CaseStatus, readonly CaseAction[]> = {
  open: ["close"],
  active: ["putOnHold", "close", "markReadmitted"],
  onHold: ["resume", "close", "markReadmitted"],
  closed: [],
  readmitted: [],
};

/** The button text of each change. */
export const caseActionLabels: Record<CaseAction, string> = {
  putOnHold: "Put on hold",
  resume: "Resume",
  close: "Close case",
  markReadmitted: "Mark readmitted",
};

/** The button text while the change is being made. */
export const caseActionRunningLabels: Record<CaseAction, string> = {
  putOnHold: "Putting on hold…",
  resume: "Resuming…",
  close: "Closing…",
  markReadmitted: "Marking readmitted…",
};

/** The toast after each change. */
export const caseActionDoneMessages: Record<CaseAction, string> = {
  putOnHold: "Case put on hold",
  resume: "Case resumed",
  close: "Case closed",
  markReadmitted: "Case marked readmitted",
};

/**
 * `true` when closing or readmitting the case cancels its care plan: a draft or active plan is canceled in the same
 * transaction (`CaseLifecyclePolicy`); a completed or canceled one is left alone.
 */
export function endingCancelsPlan(plan: CarePlanSummary | null): boolean {
  return plan?.status === "active" || plan?.status === "draft";
}
