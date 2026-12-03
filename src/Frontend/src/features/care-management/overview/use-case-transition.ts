import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { toast } from "sonner";
import {
  isStaleCaseError,
  transitionCaseMutationOptions,
} from "@/features/care-management/api/case-transitions";
import type {
  CaseAction,
  CaseTransition,
} from "@/features/care-management/api/case-transitions";
import { caseActionDoneMessages } from "@/features/care-management/overview/case-actions";
import type { ProblemDetails } from "@/shared/api";
import { toProblemDetails } from "@/shared/states/problem";

/**
 * What the last failed status change leaves on screen: `stale` when the case changed since it was read (`412`; it has
 * been reloaded, and the user may retry), else the API's problem (a `409` for a change the status no longer allows).
 */
export type CaseTransitionNotice =
  { kind: "stale" } | { kind: "problem"; problem: ProblemDetails };

/**
 * Changes the status of a case over the version the user saw (`etag` in `If-Match`). Success is a toast; the cache
 * updates itself (`transitionCaseMutationOptions`). A failure is a notice for the Overview rather than a thrown error,
 * so the page stays usable. `transition` never rejects.
 */
export function useCaseTransition(caseId: string, etag: string | null) {
  const queryClient = useQueryClient();
  const mutation = useMutation(transitionCaseMutationOptions(queryClient));
  const [notice, setNotice] = useState<CaseTransitionNotice>();

  const running: CaseAction | undefined = mutation.isPending
    ? mutation.variables.transition.action
    : undefined;

  return {
    notice,
    dismissNotice: () => {
      setNotice(undefined);
    },
    running,
    transition: async (transition: CaseTransition) => {
      setNotice(undefined);
      try {
        await mutation.mutateAsync({ caseId, etag, transition });
        toast.success(caseActionDoneMessages[transition.action]);
      } catch (error) {
        setNotice(
          isStaleCaseError(error)
            ? { kind: "stale" }
            : { kind: "problem", problem: toProblemDetails(error) },
        );
      }
    },
  };
}
