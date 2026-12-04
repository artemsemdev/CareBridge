import { useInfiniteQuery } from "@tanstack/react-query";
import { caseTimelineQueryOptions } from "@/features/insights/api/timeline";
import { utcDayOf } from "@/features/insights/timeline/timeline-days";
import { TimelineView } from "@/features/insights/timeline/TimelineView";
import type { TimelineState } from "@/features/insights/timeline/TimelineView";
import type { TimelineCategory } from "@/shared/api/generated/insights";
import { useMinuteClock } from "@/shared/hooks/use-minute-clock";

export interface TimelineTabProps {
  caseId: string;
  /** The categories in the address (`?tab=timeline&category=alert,task`); none means every category. */
  categories: readonly TimelineCategory[];
  /** Changes the categories: the case page writes them to the address. */
  onCategoriesChange: (categories: TimelineCategory[]) => void;
}

/**
 * The Timeline tab of a case (#88), for `insights.read`: the case's events from the insights projections
 * (`GET /v1/insights/cases/{caseId}/timeline`), cursor-paged into one list (`useInfiniteQuery`). The categories are
 * in the address, so a link or a reload shows the same filter; the pages are not, so a reload starts at the newest.
 * Insights is eventually consistent: an event shows once insights has consumed it, which "Refresh", window focus and
 * the live updates' insights refresh pick up.
 */
export function TimelineTab({
  caseId,
  categories,
  onCategoriesChange,
}: TimelineTabProps) {
  const query = useInfiniteQuery(caseTimelineQueryOptions(caseId, categories));
  const now = useMinuteClock();
  const today = utcDayOf(new Date(now).toISOString());

  const timeline: TimelineState = query.isPending
    ? { status: "pending" }
    : query.isError && !query.isFetchNextPageError
      ? {
          status: "error",
          error: query.error,
          retry: () => {
            void query.refetch();
          },
        }
      : {
          status: "success",
          entries: query.data.pages.flatMap((page) => page.items),
          hasMore: query.hasNextPage,
          loadingMore: query.isFetchingNextPage,
          loadMoreError: query.isFetchNextPageError ? query.error : null,
          loadMore: () => {
            void query.fetchNextPage();
          },
        };

  return (
    <TimelineView
      categories={categories}
      onCategoriesChange={onCategoriesChange}
      timeline={timeline}
      today={today}
      refreshing={query.isRefetching && !query.isFetchingNextPage}
      onRefresh={() => {
        void query.refetch();
      }}
    />
  );
}
