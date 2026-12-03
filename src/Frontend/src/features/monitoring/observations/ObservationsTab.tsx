import { useQuery } from "@tanstack/react-query";
import type { UseQueryResult } from "@tanstack/react-query";
import { cn } from "cn";
import { useId } from "react";
import type { ReactNode } from "react";
import { observationTypesQueryOptions } from "@/features/monitoring/api/observation-types";
import { caseObservationsQueryOptions } from "@/features/monitoring/api/observations";
import { observationRangeLabels } from "@/features/monitoring/observations/observation-range";
import type { ObservationRange } from "@/features/monitoring/observations/observation-range";
import { TimeRangeSelector } from "@/features/monitoring/observations/TimeRangeSelector";
import { VitalsChartList } from "@/features/monitoring/observations/VitalsChartList";
import { RecordObservationCard } from "@/features/monitoring/record/RecordObservationCard";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

export interface ObservationsTabProps {
  caseId: string;
  /** The charts' time range: the page's `range` search param. */
  range: ObservationRange;
  /** Asks for another range: the page navigates to it. */
  onRangeChange: (range: ObservationRange) => void;
  /** The user may record readings (`observations.record`): shows the record form. */
  canRecord: boolean;
  /**
   * The case's alerts, shown at the top of the side column, above the record form. Monitoring's alerts are a section
   * of their own; this tab lays them out next to the readings that raise them.
   */
  alertsPanel?: ReactNode;
}

/**
 * The Observations tab of a case (#74): the case's vitals as trend charts, one per observation type with readings in
 * the chosen range, drawn on the type's threshold bands, and, for users who may record, the record-observation form.
 *
 * - The readings come from `GET /v1/cases/{caseId}/observations` and the bands, units and ranges from
 *   `GET /v1/observation-types`, through the BFF (`/api/monitoring/...`).
 * - The range (48 hours, 7 days, 30 days) is a search param, so a link or a reload shows the same window.
 * - The page shows the tab only to users with `observations.read` (coordinators and clinicians, ADR-018 §4).
 */
export function ObservationsTab({
  caseId,
  range,
  onRangeChange,
  canRecord,
  alertsPanel,
}: ObservationsTabProps) {
  const headingId = useId();
  const types = useQuery(observationTypesQueryOptions());
  const observations = useQuery(caseObservationsQueryOptions(caseId, range));
  const side = canRecord || alertsPanel !== undefined;

  return (
    <div
      className={cn(
        "grid gap-6",
        side && "lg:grid-cols-[minmax(0,1fr)_minmax(18rem,22rem)]",
      )}
    >
      <section
        aria-labelledby={headingId}
        className="flex min-w-0 flex-col gap-4"
      >
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id={headingId} className="text-xl font-semibold tracking-tight">
            Vitals
          </h2>
          <TimeRangeSelector value={range} onChange={onRangeChange} />
        </div>
        <QueryState
          queries={[types, observations]}
          loading={
            <LoadingSkeleton variant="cards" label="Loading the readings…" />
          }
        >
          {types.data !== undefined && observations.data !== undefined && (
            <VitalsChartList
              types={types.data}
              observations={observations.data}
              rangeLabel={observationRangeLabels[range]}
              busy={observations.isFetching}
            />
          )}
        </QueryState>
      </section>
      {side && (
        <div className="flex min-w-0 flex-col gap-6">
          {alertsPanel}
          {canRecord && (
            <QueryState
              queries={[types]}
              loading={
                <LoadingSkeleton variant="list" label="Loading the form…" />
              }
            >
              {types.data !== undefined && (
                <RecordObservationCard caseId={caseId} types={types.data} />
              )}
            </QueryState>
          )}
        </div>
      )}
    </div>
  );
}

interface QueryStateProps {
  queries: UseQueryResult[];
  loading: ReactNode;
  children: ReactNode;
}

/**
 * The content once its queries have data: a skeleton while one is pending, and the first error's problem details
 * with "Try again" (which refetches the failed ones) when one failed.
 */
function QueryState({ queries, loading, children }: QueryStateProps) {
  const failed = queries.filter((query) => query.isError);
  const [error] = failed;
  if (error !== undefined) {
    return (
      <ProblemDetailsAlert
        problem={toProblemDetails(error.error)}
        action={
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              failed.forEach((query) => {
                void query.refetch();
              });
            }}
          >
            Try again
          </Button>
        }
      />
    );
  }
  if (queries.some((query) => query.isPending)) {
    return loading;
  }
  return children;
}
