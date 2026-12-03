import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { toast } from "sonner";
import {
  completeMilestoneMutationOptions,
  isStalePlanError,
  skipMilestoneMutationOptions,
} from "@/features/care-management/api/care-plan";
import type { VersionedCarePlan } from "@/features/care-management/api/care-plan";
import type { RunningChange } from "@/features/care-management/care-plan/CarePlanView";
import type { ProblemDetails } from "@/shared/api";
import type { MilestoneResponse } from "@/shared/api/generated/care-management";
import { toProblemDetails } from "@/shared/states/problem";

/**
 * What the last failed change leaves on screen: `stale` when the plan changed since it was read (`412`; it has been
 * reloaded, and the user may retry), else the API's problem (a `409` for a milestone that can no longer change, for
 * example).
 */
export type MilestoneActionNotice =
  { kind: "stale" } | { kind: "problem"; problem: ProblemDetails };

/**
 * Completes and skips the milestones of a case's plan, over the version the user saw (`plan.etag` in `If-Match`).
 * Success is a toast; the cache updates itself (`completeMilestoneMutationOptions`). A failure is a notice for the
 * tab rather than a thrown error, so the plan stays usable. The returned actions never reject.
 */
export function useMilestoneActions(
  caseId: string,
  plan: VersionedCarePlan | undefined,
) {
  const queryClient = useQueryClient();
  const complete = useMutation(completeMilestoneMutationOptions(queryClient));
  const skip = useMutation(skipMilestoneMutationOptions(queryClient));
  const [notice, setNotice] = useState<MilestoneActionNotice>();

  async function run(change: () => Promise<unknown>, success: string) {
    setNotice(undefined);
    try {
      await change();
      toast.success(success);
    } catch (error) {
      setNotice(
        isStalePlanError(error)
          ? { kind: "stale" }
          : { kind: "problem", problem: toProblemDetails(error) },
      );
    }
  }

  const etag = plan?.etag ?? null;
  const running: RunningChange | undefined = complete.isPending
    ? { milestoneId: complete.variables.milestoneId, action: "complete" }
    : skip.isPending
      ? { milestoneId: skip.variables.milestoneId, action: "skip" }
      : undefined;

  return {
    notice,
    dismissNotice: () => {
      setNotice(undefined);
    },
    running,
    complete: (milestone: MilestoneResponse) =>
      run(
        () => complete.mutateAsync({ caseId, milestoneId: milestone.id, etag }),
        `Completed: ${milestone.title}`,
      ),
    skip: (milestone: MilestoneResponse, reason: string) =>
      run(
        () =>
          skip.mutateAsync({ caseId, milestoneId: milestone.id, etag, reason }),
        `Skipped: ${milestone.title}`,
      ),
  };
}
