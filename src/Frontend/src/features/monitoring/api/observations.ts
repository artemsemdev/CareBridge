import { mutationOptions, queryOptions } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { alertKeys } from "@/features/monitoring/api/alerts";
import { markOwnObservation } from "@/features/monitoring/api/own-observations";
import { observationRangeHours } from "@/features/monitoring/observations/observation-range";
import type { ObservationRange } from "@/features/monitoring/observations/observation-range";
import { createQueryKeys, unwrap } from "@/shared/api";
import { monitoringApi } from "@/shared/api/generated/monitoring";
import type {
  ObservationResponse,
  RecordObservationRequest,
} from "@/shared/api/generated/monitoring";

/**
 * The readings of one case over one range. The range is optional only so that an invalidation can name the case
 * alone (`observationKeys.list({ caseId })`), which matches every range of the case by prefix.
 */
export interface CaseObservationsParams {
  caseId: string;
  range?: ObservationRange;
}

/** The query keys of the observations: `["monitoring", "observations", "list", { caseId, range }]`. */
export const observationKeys = createQueryKeys<CaseObservationsParams>(
  "monitoring",
  "observations",
);

/** Readings per request: the API's maximum. */
export const observationPageSize = 100;

/** The most pages one chart load follows: 1,000 readings, about one every 45 minutes over 30 days. */
export const maxObservationPages = 10;

/** The readings of a case in a time window, newest first, as the charts draw them. */
export interface CaseObservations {
  /** The readings, newest effective time first (the API's order). */
  items: ObservationResponse[];
  /** The start of the window (ISO 8601, UTC): the `effectiveFrom` sent. */
  from: string;
  /** When the window was read (ISO 8601, UTC): the right edge of the charts. */
  to: string;
  /** False when the window holds more readings than `maxObservationPages` pages: the oldest ones are missing. */
  complete: boolean;
}

/**
 * The readings of a case over the last `range` (`GET /v1/cases/{caseId}/observations`, `effectiveFrom` = now minus the
 * range). A chart needs the whole window at once, so the query follows the cursor itself, up to
 * `maxObservationPages` pages, rather than paging with "Load more" like the case list. The window ends when the query
 * runs, so a refetch (after a new reading, or when the data is stale) moves it on to the current time.
 */
export function caseObservationsQueryOptions(
  caseId: string,
  range: ObservationRange,
) {
  return queryOptions({
    queryKey: observationKeys.list({ caseId, range }),
    queryFn: async ({ signal }): Promise<CaseObservations> => {
      const to = new Date();
      const from = new Date(
        to.getTime() - observationRangeHours[range] * 60 * 60 * 1000,
      );
      const items: ObservationResponse[] = [];
      let cursor: string | undefined;
      for (let page = 0; page < maxObservationPages; page += 1) {
        const result = await unwrap(
          monitoringApi.GET("/v1/cases/{caseId}/observations", {
            params: {
              path: { caseId },
              query: {
                effectiveFrom: from.toISOString(),
                pageSize: observationPageSize,
                ...(cursor === undefined ? {} : { cursor }),
              },
            },
            signal,
          }),
        );
        items.push(...result.items);
        if (!result.hasMore || result.nextCursor === null) {
          return observationWindow(items, from, to, true);
        }
        cursor = result.nextCursor;
      }
      return observationWindow(items, from, to, false);
    },
  });
}

function observationWindow(
  items: ObservationResponse[],
  from: Date,
  to: Date,
  complete: boolean,
): CaseObservations {
  return { items, from: from.toISOString(), to: to.toISOString(), complete };
}

/** The key of the record mutation: the alerts panel reads the recordings of its case from the mutation cache. */
export const recordObservationMutationKey = [
  ...observationKeys.all,
  "record",
] as const;

export interface RecordObservationVariables {
  request: RecordObservationRequest;
  /** One key per submission (`SubmissionKey`), reused when the user retries the same submission. */
  idempotencyKey: string;
}

/**
 * Records one reading by hand (`POST /v1/observations`, `observations.record`), with the required `Idempotency-Key`:
 * a retry with the same key replays the first answer instead of storing the reading twice.
 *
 * A new reading changes every range of the case's charts, so all of them are invalidated by the case's prefix, and
 * the mutation stays pending until the open one has refetched: the new point is on the chart when the form says
 * "recorded".
 *
 * A reading may raise an alert, which the rules engine does on a durable queue after the request (ADR-014: 30 s at
 * p95). So the alerts (the case's, the queue, the sidebar's counters) are invalidated too, without waiting for them,
 * and the case's alerts panel polls for a while after a recording (`caseAlertsPollInterval`, which finds the recording
 * through this mutation's key, `recordObservationMutationKey`).
 */
export function recordObservationMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: recordObservationMutationKey,
    mutationFn: ({ request, idempotencyKey }: RecordObservationVariables) =>
      unwrap(
        monitoringApi.POST("/v1/observations", {
          body: request,
          params: { header: { "Idempotency-Key": idempotencyKey } },
        }),
      ),
    onSuccess: (recorded) => {
      // An alert the reading raises is this user's doing: the live updates hook does not toast it (#81).
      markOwnObservation(recorded.id);
      void queryClient.invalidateQueries({ queryKey: alertKeys.all });
      return queryClient.invalidateQueries({
        queryKey: observationKeys.list({ caseId: recorded.caseId }),
      });
    },
  });
}
