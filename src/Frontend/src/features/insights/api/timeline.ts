import { infiniteQueryOptions } from "@tanstack/react-query";
import { unwrap } from "@/shared/api";
import { insightsApi } from "@/shared/api/generated/insights";
import type { TimelineCategory } from "@/shared/api/generated/insights";
import { insightsKeys } from "@/features/insights/api/insights";

/** Entries per page: the API's default, enough to fill a screen and more. */
export const timelinePageSize = 25;

/**
 * A case's timeline (`GET /v1/insights/cases/{caseId}/timeline`, #88): newest first, one page per cursor, only the
 * categories chosen (none: every category). Changing the categories is another query, which starts at the first page,
 * as the API requires. Under `insightsKeys.all`, so the live updates' `invalidateInsights` (2 and 10 seconds after an
 * alert or task push) refreshes it too: insights consumes the same events, a moment later.
 */
export function caseTimelineQueryOptions(
  caseId: string,
  categories: readonly TimelineCategory[],
) {
  return infiniteQueryOptions({
    queryKey: insightsKeys.timeline(caseId, categories),
    queryFn: ({ pageParam, signal }) =>
      unwrap(
        insightsApi.GET("/v1/insights/cases/{caseId}/timeline", {
          params: {
            path: { caseId },
            query: {
              category: categories.length === 0 ? undefined : [...categories],
              cursor: pageParam,
              pageSize: timelinePageSize,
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
    staleTime: 10_000,
    refetchOnWindowFocus: true,
  });
}
