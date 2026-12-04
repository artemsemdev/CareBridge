import { useMutationState, useQuery } from "@tanstack/react-query";
import { CaseAlertsCard } from "@/features/monitoring/alerts/CaseAlertsCard";
import {
  alertRefreshInterval,
  caseAlertsQueryOptions,
} from "@/features/monitoring/api/alerts";
import { recordObservationMutationKey } from "@/features/monitoring/api/observations";
import type { RecordObservationVariables } from "@/features/monitoring/api/observations";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { liveRefetchInterval } from "@/shared/live";
import { Button } from "@/shared/ui/button";

const refreshInterval = liveRefetchInterval(alertRefreshInterval);

/** How often the panel looks for the alert a reading may raise, and for how long after the reading was recorded. */
export const caseAlertsPollInterval = 2_000;
export const caseAlertsPollWindow = 30_000;

/** When a reading was last recorded for the case in this tab (the record mutation's cache), or `undefined`. */
function useLastRecording(caseId: string): number | undefined {
  const times = useMutationState({
    filters: { mutationKey: recordObservationMutationKey, status: "success" },
    select: (mutation) =>
      (mutation.state.variables as RecordObservationVariables | undefined)
        ?.request.caseId === caseId
        ? mutation.state.submittedAt
        : 0,
  });
  const last = Math.max(0, ...times);
  return last === 0 ? undefined : last;
}

/**
 * The case's unresolved alerts (#74, #75) at the top of the Observations tab, for `alerts.read`
 * (`GET /v1/alerts?caseId=&status=open&status=acknowledged`), shown by `CaseAlertsCard`.
 *
 * The rules raise an alert asynchronously, after the reading's request (ADR-014: 30 s at p95). Recording a reading
 * invalidates the alerts (`recordObservationMutationOptions`), and the panel then polls every 2 s until 30 s after the
 * recording, which it finds in the mutation cache, so a new alert shows without a reload. Otherwise it refreshes like the
 * queue: on each push of the live connection (#81), with a 5-minute safety net, or every 30 s without one.
 */
export function CaseAlertsPanel({ caseId }: { caseId: string }) {
  const recordedAt = useLastRecording(caseId);
  const query = useQuery({
    ...caseAlertsQueryOptions(caseId),
    refetchInterval: () =>
      recordedAt !== undefined && Date.now() - recordedAt < caseAlertsPollWindow
        ? caseAlertsPollInterval
        : refreshInterval(),
  });

  return (
    <CaseAlertsCard
      caseId={caseId}
      alerts={query.data?.items}
      hasMore={query.data?.hasMore}
      placeholder={
        query.isPending ? (
          <LoadingSkeleton variant="list" rows={2} label="Loading alerts…" />
        ) : query.isError ? (
          <ProblemDetailsAlert
            problem={toProblemDetails(query.error)}
            action={
              <Button
                variant="outline"
                size="sm"
                onClick={() => {
                  void query.refetch();
                }}
              >
                Try again
              </Button>
            }
          />
        ) : undefined
      }
    />
  );
}
