import { BellOffIcon, CheckCheckIcon, SearchXIcon, XIcon } from "lucide-react";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";

/** The queue with no alerts: nothing needs anyone, or the filters match nothing. */
export function AlertQueueEmpty({
  filtered,
  onClearFilters,
}: {
  filtered: boolean;
  onClearFilters: () => void;
}) {
  return filtered ? (
    <EmptyState
      icon={SearchXIcon}
      title="No alerts match these filters"
      description="Change or clear the filters to see more alerts."
      action={
        <Button variant="outline" onClick={onClearFilters}>
          Clear filters
        </Button>
      }
    />
  ) : (
    <EmptyState
      icon={BellOffIcon}
      title="No alerts to triage"
      description="Open and acknowledged alerts appear here as the monitoring rules raise them."
    />
  );
}

/** The selection's actions, while alerts are selected: acknowledge them all (Shift+A) or clear the selection. */
export function BulkActionBar({
  count,
  running,
  onAcknowledge,
  onClear,
}: {
  count: number;
  running: boolean;
  onAcknowledge: () => void;
  onClear: () => void;
}) {
  return (
    <div
      role="region"
      aria-label="Selected alerts"
      className="flex flex-wrap items-center gap-3 rounded-lg border bg-muted/40 px-4 py-2"
    >
      <p className="text-sm font-medium">
        {count} {count === 1 ? "alert" : "alerts"} selected
      </p>
      <Button
        size="sm"
        disabled={running}
        aria-keyshortcuts="Shift+A"
        onClick={onAcknowledge}
      >
        <CheckCheckIcon aria-hidden="true" />
        {running ? "Acknowledging…" : "Acknowledge selected"}
      </Button>
      <Button size="sm" variant="ghost" onClick={onClear}>
        <XIcon aria-hidden="true" />
        Clear selection
      </Button>
    </div>
  );
}

/** Below the rows: how many are shown, politely announced when it changes, and "Load more" while the API has more. */
export function AlertQueueFooter({
  count,
  hasMore,
  loading,
  onLoadMore,
}: {
  count: number;
  hasMore: boolean;
  loading: boolean;
  onLoadMore: () => void;
}) {
  return (
    <div className="flex flex-wrap items-center justify-between gap-4">
      <p
        role="status"
        aria-live="polite"
        className="text-sm text-muted-foreground"
      >
        {hasMore
          ? `Showing the first ${String(count)} alerts.`
          : `Showing all ${String(count)} ${count === 1 ? "alert" : "alerts"}.`}
      </p>
      {hasMore && (
        <Button variant="outline" disabled={loading} onClick={onLoadMore}>
          {loading ? "Loading more…" : "Load more"}
        </Button>
      )}
    </div>
  );
}
