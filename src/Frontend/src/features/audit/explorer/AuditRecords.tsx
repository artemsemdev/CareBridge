import { ScrollTextIcon } from "lucide-react";
import type { AuditSearch } from "@/features/audit/explorer/audit-search";
import { AuditRecordTable } from "@/features/audit/explorer/AuditRecordTable";
import type { AuditRecordSummary } from "@/shared/api/generated/audit";
import { EmptyState } from "@/shared/states/EmptyState";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";
import { Card } from "@/shared/ui/card";

/** The list's read in its state: loading, failed, or the records loaded so far. */
export type AuditRecordsState =
  | { status: "pending" }
  | { status: "error"; error: unknown; retry: () => void }
  | {
      status: "success";
      records: readonly AuditRecordSummary[];
      hasMore: boolean;
      loadingMore: boolean;
      /** The error of the last "Load more", if it failed: the records already loaded stay. */
      loadMoreError: unknown;
      loadMore: () => void;
    };

interface AuditRecordsProps {
  /** The address's search params, which the links to the records keep. */
  search: AuditSearch;
  records: AuditRecordsState;
  /** Whether a filter is set: the empty list then says no record matches, not that the log is empty. */
  filtered: boolean;
  onClearFilters: () => void;
}

/** The records in their state: a placeholder, the problem with "Try again", none, or the table with "Load more". */
export function AuditRecords({
  search,
  records,
  filtered,
  onClearFilters,
}: AuditRecordsProps) {
  if (records.status === "pending") {
    return (
      <LoadingSkeleton
        variant="table"
        rows={5}
        label="Loading the audit records…"
      />
    );
  }
  if (records.status === "error") {
    return (
      <ProblemDetailsAlert
        problem={toProblemDetails(records.error)}
        action={
          <Button variant="outline" size="sm" onClick={records.retry}>
            Try again
          </Button>
        }
      />
    );
  }
  if (records.records.length === 0) {
    return (
      <EmptyState
        icon={ScrollTextIcon}
        headingLevel={3}
        title={filtered ? "No records match these filters" : "No records yet"}
        description={
          filtered
            ? "Check the IDs and the dates, or clear the filters."
            : "Every event the contexts publish, and every read of a case, is recorded here."
        }
        action={
          filtered ? (
            <Button variant="outline" onClick={onClearFilters}>
              Clear filters
            </Button>
          ) : undefined
        }
      />
    );
  }
  return (
    <div className="flex flex-col gap-3">
      <Card className="gap-0 overflow-hidden py-0">
        <AuditRecordTable search={search} records={records.records} />
      </Card>
      <p role="status" className="text-sm text-muted-foreground">
        {records.records.length === 1
          ? "Showing 1 record"
          : `Showing ${String(records.records.length)} records`}
        {records.hasMore ? ", newest first; there are more." : "."}
      </p>
      {records.loadMoreError !== null && (
        <ProblemDetailsAlert
          problem={toProblemDetails(records.loadMoreError)}
        />
      )}
      {records.hasMore && (
        <Button
          variant="outline"
          className="self-start"
          disabled={records.loadingMore}
          onClick={records.loadMore}
        >
          {records.loadingMore ? "Loading more…" : "Load more"}
        </Button>
      )}
    </div>
  );
}
