import { mutationOptions, queryOptions } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { caseKeys } from "@/features/care-management/api/cases";
import { createQueryKeys, isApiError, unwrapVersioned } from "@/shared/api";
import type { Versioned } from "@/shared/api";
import { careManagementApi } from "@/shared/api/generated/care-management";
import type { CarePlanResponse } from "@/shared/api/generated/care-management";

/**
 * The query keys of the care plans: `["care-management", "care-plans", "detail", caseId]`. A case has one current
 * plan, which the API addresses through the case (`/v1/cases/{id}/care-plan`), so the plan is keyed by the case id.
 */
export const carePlanKeys = createQueryKeys("care-management", "care-plans");

/** A care plan with its version: the `ETag` to send back in `If-Match` with the next milestone change. */
export type VersionedCarePlan = Versioned<CarePlanResponse>;

/** The current care plan of a case with its ETag (`GET /v1/cases/{id}/care-plan`). */
export function carePlanQueryOptions(caseId: string) {
  return queryOptions({
    queryKey: carePlanKeys.detail(caseId),
    queryFn: ({ signal }) =>
      unwrapVersioned(
        careManagementApi.GET("/v1/cases/{id}/care-plan", {
          params: { path: { id: caseId } },
          signal,
        }),
      ),
  });
}

/** A change to one milestone, made over the plan's version as the user saw it. */
export interface MilestoneChange {
  caseId: string;
  milestoneId: string;
  /** The plan's ETag as read (`VersionedCarePlan.etag`). */
  etag: string | null;
}

export interface SkipMilestoneVariables extends MilestoneChange {
  /** Why the milestone does not apply: 1 to 500 characters. */
  reason: string;
}

/** `true` for the API's `412`: the plan changed since the user read it, so the change was not made. */
export function isStalePlanError(error: unknown): boolean {
  return isApiError(error) && error.status === 412;
}

function milestonePath(change: MilestoneChange) {
  return {
    // Without an ETag the API answers 428, which the screen shows like any other refusal.
    header: { "If-Match": change.etag ?? "" },
    path: { id: change.caseId, milestoneId: change.milestoneId },
  };
}

/**
 * What a milestone change does to the cache. On success the API answers with the whole plan and its new ETag, which
 * replaces the cached plan at once (`setQueryData`, no refetch). The case's summary (its milestone statuses, on the
 * Overview) and the lists are invalidated through the key factory, and the mutation stays pending until the case has
 * refetched, so every tab agrees when the buttons come back. On `412` the cached plan is stale: it is refetched, so
 * the user can retry on the current version.
 */
function milestoneChangeCallbacks(queryClient: QueryClient) {
  return {
    onSuccess: (changed: VersionedCarePlan, { caseId }: MilestoneChange) => {
      queryClient.setQueryData(carePlanKeys.detail(caseId), changed);
      return Promise.all([
        queryClient.invalidateQueries({ queryKey: caseKeys.detail(caseId) }),
        queryClient.invalidateQueries({ queryKey: caseKeys.lists() }),
      ]);
    },
    onError: (error: unknown, { caseId }: MilestoneChange) =>
      isStalePlanError(error)
        ? queryClient.invalidateQueries({
            queryKey: carePlanKeys.detail(caseId),
          })
        : undefined,
  };
}

/** Completes a pending or due milestone by hand, as a coordinator (`POST .../milestones/{milestoneId}:complete`). */
export function completeMilestoneMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...carePlanKeys.all, "complete"],
    mutationFn: (change: MilestoneChange) =>
      unwrapVersioned(
        careManagementApi.POST(
          "/v1/cases/{id}/care-plan/milestones/{milestoneId}:complete",
          { params: milestonePath(change) },
        ),
      ),
    ...milestoneChangeCallbacks(queryClient),
  });
}

/** Skips a pending or due milestone that does not apply, with a reason (`POST .../milestones/{milestoneId}:skip`). */
export function skipMilestoneMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...carePlanKeys.all, "skip"],
    mutationFn: ({ reason, ...change }: SkipMilestoneVariables) =>
      unwrapVersioned(
        careManagementApi.POST(
          "/v1/cases/{id}/care-plan/milestones/{milestoneId}:skip",
          { params: milestonePath(change), body: { reason } },
        ),
      ),
    ...milestoneChangeCallbacks(queryClient),
  });
}
