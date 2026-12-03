import {
  infiniteQueryOptions,
  mutationOptions,
  queryOptions,
} from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import type { CaseListParams } from "@/features/care-management/cases/case-list-search";
import { createQueryKeys, unwrap, unwrapVersioned } from "@/shared/api";
import type { Versioned } from "@/shared/api";
import { careManagementApi } from "@/shared/api/generated/care-management";
import type {
  CaseResponse,
  OpenCaseRequest,
} from "@/shared/api/generated/care-management";

/** The query keys of the cases resource: `["care-management", "cases", ...]` (src/features/README.md). */
export const caseKeys = createQueryKeys<CaseListParams>(
  "care-management",
  "cases",
);

/** Rows per page of the case list. The API allows 1 to 100 and defaults to 25. */
export const casePageSize = 25;

/**
 * The case list, one page per API call (`GET /v1/cases`, cursor pagination): the first page without a cursor, each
 * next one with the `nextCursor` of the page before, until `hasMore` is false. The filters and the sort are the query
 * key, so each combination is its own cached list, and every page of a list is requested with the same sort (the API
 * refuses a cursor of another sort).
 */
export function caseListQueryOptions(params: CaseListParams) {
  return infiniteQueryOptions({
    queryKey: caseKeys.list(params),
    queryFn: ({ pageParam, signal }) =>
      unwrap(
        careManagementApi.GET("/v1/cases", {
          params: {
            query: {
              ...params,
              pageSize: casePageSize,
              ...(pageParam === undefined ? {} : { cursor: pageParam }),
            },
          },
          signal,
        }),
      ),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (lastPage) =>
      lastPage.hasMore && lastPage.nextCursor !== null
        ? lastPage.nextCursor
        : undefined,
  });
}

/** A case with its version: the `ETag` to send back in `If-Match` with the next status change. */
export type VersionedCase = Versioned<CaseResponse>;

/** One case with its current care plan and its ETag (`GET /v1/cases/{id}`). */
export function caseQueryOptions(id: string) {
  return queryOptions({
    queryKey: caseKeys.detail(id),
    queryFn: ({ signal }) =>
      unwrapVersioned(
        careManagementApi.GET("/v1/cases/{id}", {
          params: { path: { id } },
          signal,
        }),
      ),
  });
}

export interface OpenCaseVariables {
  request: OpenCaseRequest;
  /** One key per submission (`crypto.randomUUID()`), reused when the user retries the same submission. */
  idempotencyKey: string;
}

/**
 * Opens a case at intake (`POST /v1/cases`). The API answers with the new case, its activated care plan and its ETag,
 * which seed the case's detail query, so the detail page can show it (and change its status) at once without fetching
 * it again (the intake form navigates there on success).
 *
 * A new case changes every list, so the lists are invalidated, but not refetched here (`refetchType: "none"`): the
 * user leaves the list for the new case, and a list refetches when it is shown again. Unlike the general convention
 * (src/features/README.md), the mutation does not wait for a refetch, so the navigation is immediate.
 */
export function openCaseMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...caseKeys.all, "open"],
    mutationFn: ({ request, idempotencyKey }: OpenCaseVariables) =>
      unwrapVersioned(
        careManagementApi.POST("/v1/cases", {
          body: request,
          params: { header: { "Idempotency-Key": idempotencyKey } },
        }),
      ),
    onSuccess: async (opened) => {
      queryClient.setQueryData(caseKeys.detail(opened.data.id), opened);
      await queryClient.invalidateQueries({
        queryKey: caseKeys.lists(),
        refetchType: "none",
      });
    },
  });
}
