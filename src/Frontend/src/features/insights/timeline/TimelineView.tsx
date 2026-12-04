import { HistoryIcon, RefreshCwIcon } from "lucide-react";
import { useId } from "react";
import { TimelineEntryItem } from "@/features/insights/timeline/TimelineEntryItem";
import { TimelineFilters } from "@/features/insights/timeline/TimelineFilters";
import {
  formatDayHeading,
  groupByDay,
} from "@/features/insights/timeline/timeline-days";
import { useInfiniteScroll } from "@/features/insights/timeline/use-infinite-scroll";
import type {
  TimelineCategory,
  TimelineEntry,
} from "@/shared/api/generated/insights";
import { EmptyState } from "@/shared/states/EmptyState";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

/** The timeline's read in its state: loading, failed, or the entries loaded so far. */
export type TimelineState =
  | { status: "pending" }
  | { status: "error"; error: unknown; retry: () => void }
  | {
      status: "success";
      entries: readonly TimelineEntry[];
      hasMore: boolean;
      loadingMore: boolean;
      /** The error of the last "load more", if it failed: the entries already loaded stay. */
      loadMoreError: unknown;
      loadMore: () => void;
    };

export interface TimelineViewProps {
  categories: readonly TimelineCategory[];
  onCategoriesChange: (categories: TimelineCategory[]) => void;
  timeline: TimelineState;
  /** Today's UTC date (`2026-12-04`), for the "Today" and "Yesterday" headings. */
  today: string;
  onRefresh: () => void;
  refreshing: boolean;
}

/**
 * A case's timeline (#88): every event of the case newest first, grouped by UTC day under a heading each, filtered by
 * category. The next page loads as the end of the list scrolls into view, or with "Load more", which keyboard and
 * screen reader users reach in the tab order; a status line says how many entries are shown.
 */
export function TimelineView({
  categories,
  onCategoriesChange,
  timeline,
  today,
  onRefresh,
  refreshing,
}: TimelineViewProps) {
  const headingId = useId();
  const canLoadMore =
    timeline.status === "success" &&
    timeline.hasMore &&
    !timeline.loadingMore &&
    timeline.loadMoreError === null;
  const marker = useInfiniteScroll<HTMLDivElement>(canLoadMore, () => {
    if (timeline.status === "success") {
      timeline.loadMore();
    }
  });

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex flex-col gap-1">
          <h2 id={headingId} className="text-lg font-semibold">
            Timeline
          </h2>
          <p className="text-sm text-muted-foreground">
            What happened to this case, newest first. Times are UTC; new events
            show a few seconds after they happen.
          </p>
        </div>
        <Button variant="outline" disabled={refreshing} onClick={onRefresh}>
          <RefreshCwIcon aria-hidden="true" />
          {refreshing ? "Refreshing…" : "Refresh"}
        </Button>
      </div>
      <TimelineFilters categories={categories} onChange={onCategoriesChange} />
      {timeline.status === "pending" ? (
        <LoadingSkeleton variant="list" label="Loading the timeline…" />
      ) : timeline.status === "error" ? (
        <ProblemDetailsAlert
          problem={toProblemDetails(timeline.error)}
          action={
            <Button variant="outline" size="sm" onClick={timeline.retry}>
              Try again
            </Button>
          }
        />
      ) : timeline.entries.length === 0 ? (
        <EmptyState
          icon={HistoryIcon}
          headingLevel={3}
          title={
            categories.length === 0
              ? "No events yet"
              : "No events in these categories"
          }
          description={
            categories.length === 0
              ? "The case's events (its plan, readings, alerts, tasks, appointments and notifications) appear here as they happen."
              : "Choose other categories, or show them all."
          }
          action={
            categories.length === 0 ? undefined : (
              <Button
                variant="outline"
                onClick={() => {
                  onCategoriesChange([]);
                }}
              >
                Show every category
              </Button>
            )
          }
        />
      ) : (
        <div className="flex flex-col gap-4">
          {groupByDay(timeline.entries).map(({ day, entries }) => (
            <section
              key={day}
              aria-labelledby={`${headingId}-${day}`}
              data-timeline-day={day}
              className="flex flex-col gap-2"
            >
              <h3
                id={`${headingId}-${day}`}
                className="text-sm font-semibold text-muted-foreground"
              >
                {formatDayHeading(day, today)}
              </h3>
              <ol className="flex flex-col divide-y rounded-lg border">
                {entries.map((entry) => (
                  <TimelineEntryItem key={entry.eventId} entry={entry} />
                ))}
              </ol>
            </section>
          ))}
          <div ref={marker} aria-hidden="true" />
          <p role="status" className="text-sm text-muted-foreground">
            {timeline.entries.length === 1
              ? "Showing 1 event"
              : `Showing ${String(timeline.entries.length)} events`}
            {timeline.hasMore ? ", more load as you scroll." : ", all of them."}
          </p>
          {timeline.loadMoreError !== null && (
            <ProblemDetailsAlert
              problem={toProblemDetails(timeline.loadMoreError)}
            />
          )}
          {timeline.hasMore && (
            <Button
              variant="outline"
              className="self-start"
              disabled={timeline.loadingMore}
              onClick={timeline.loadMore}
            >
              {timeline.loadingMore ? "Loading more…" : "Load more"}
            </Button>
          )}
        </div>
      )}
    </section>
  );
}
