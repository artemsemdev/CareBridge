import { mutationOptions } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { carePlanKeys } from "@/features/care-management/api/care-plan";
import { caseKeys } from "@/features/care-management/api/cases";
import type { VersionedCase } from "@/features/care-management/api/cases";
import type { ClosingOutcome } from "@/features/care-management/components/case-outcomes";
import { isApiError, unwrapVersioned } from "@/shared/api";
import { careManagementApi } from "@/shared/api/generated/care-management";

/**
 * A status change of a case, as `POST /v1/cases/{id}:transition` takes it: put on hold with a reason (1 to 500
 * characters), resume, close with an outcome, or mark the patient readmitted. Which ones a status allows is
 * `overview/case-actions.ts`.
 */
export type CaseTransition =
  | { action: "putOnHold"; reason: string }
  | { action: "resume" }
  | { action: "close"; outcome: ClosingOutcome }
  | { action: "markReadmitted" };

/** The name of a status change (`putOnHold`, `resume`, `close`, `markReadmitted`). */
export type CaseAction = CaseTransition["action"];

/** A status change, made over the case's version as the user saw it. */
export interface CaseTransitionVariables {
  caseId: string;
  /** The case's ETag as read (`VersionedCase.etag`). */
  etag: string | null;
  transition: CaseTransition;
}

/** `true` for the API's `412`: the case changed since the user read it, so the change was not made. */
export function isStaleCaseError(error: unknown): boolean {
  return isApiError(error) && error.status === 412;
}

/**
 * Changes the status of a case under `If-Match` (`POST /v1/cases/{id}:transition`, `cases.write`).
 *
 * On success the API answers with the case and its new ETag, which replace the cached case at once (`setQueryData`, no
 * refetch). Closing and readmission cancel the care plan in the same transaction, so the plan is invalidated, and the
 * lists too (they show the status); the mutation stays pending until what is on screen has refetched. On `412` the
 * cached case is stale: it is refetched, so the user sees the current status and can retry on the current version.
 */
export function transitionCaseMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...caseKeys.all, "transition"],
    mutationFn: ({ caseId, etag, transition }: CaseTransitionVariables) =>
      unwrapVersioned(
        careManagementApi.POST("/v1/cases/{id}:transition", {
          params: {
            // Without an ETag the API answers 428, which the screen shows like any other refusal.
            header: { "If-Match": etag ?? "" },
            path: { id: caseId },
          },
          body: transition,
        }),
      ),
    onSuccess: (changed: VersionedCase, { caseId }) => {
      queryClient.setQueryData(caseKeys.detail(caseId), changed);
      return Promise.all([
        queryClient.invalidateQueries({
          queryKey: carePlanKeys.detail(caseId),
        }),
        queryClient.invalidateQueries({ queryKey: caseKeys.lists() }),
      ]);
    },
    onError: (error, { caseId }) =>
      isStaleCaseError(error)
        ? queryClient.invalidateQueries({ queryKey: caseKeys.detail(caseId) })
        : undefined,
  });
}
