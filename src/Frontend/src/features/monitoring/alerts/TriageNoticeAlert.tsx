import { CircleCheckIcon, InfoIcon, RefreshCwIcon, XIcon } from "lucide-react";
import { batchOutcomeLabels } from "@/features/monitoring/alerts/batch-outcome";
import type { TriageNotice } from "@/features/monitoring/alerts/use-alert-triage";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import {
  Alert,
  AlertAction,
  AlertDescription,
  AlertTitle,
} from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";

const actionWords = {
  acknowledge: "acknowledged",
  resolve: "resolved",
} as const;

/**
 * The outcome of the last triage action above the queue, as a status (read politely, once): a batch's per-item
 * outcomes, an alert that changed elsewhere (`412`) or was handled elsewhere (`409`), or the API's problem. The queue
 * below is already up to date when it shows.
 */
export function TriageNoticeAlert({
  notice,
  onDismiss,
}: {
  notice: TriageNotice;
  onDismiss: () => void;
}) {
  const dismiss = (
    <Button variant="ghost" size="icon-sm" onClick={onDismiss}>
      <XIcon aria-hidden="true" />
      <span className="sr-only">Dismiss</span>
    </Button>
  );
  if (notice.kind === "problem") {
    return <ProblemDetailsAlert problem={notice.problem} action={dismiss} />;
  }
  if (notice.kind === "batch") {
    const { summary } = notice;
    return (
      <Alert role="status">
        {summary.misses.length === 0 ? (
          <CircleCheckIcon aria-hidden="true" />
        ) : (
          <RefreshCwIcon aria-hidden="true" />
        )}
        <AlertTitle>{summary.text}</AlertTitle>
        {summary.misses.length > 0 && (
          <AlertDescription>
            <p>
              These alerts were not acknowledged. The queue below shows them as
              they are now:
            </p>
            <ul className="list-disc pl-5">
              {summary.misses.map((miss) => (
                <li key={miss.id}>
                  {miss.title}: {batchOutcomeLabels[miss.outcome]}
                </li>
              ))}
            </ul>
          </AlertDescription>
        )}
        <AlertAction>{dismiss}</AlertAction>
      </Alert>
    );
  }
  const changed = notice.kind === "stale";
  return (
    <Alert role="status">
      {changed ? (
        <RefreshCwIcon aria-hidden="true" />
      ) : (
        <InfoIcon aria-hidden="true" />
      )}
      <AlertTitle>
        {changed ? "The alert changed" : "The alert was already handled"}
      </AlertTitle>
      <AlertDescription>
        {changed
          ? `Someone changed "${notice.title}" since the queue was loaded, so it was not ${actionWords[notice.action]}. The queue has been refreshed: check the alert and try again.`
          : `"${notice.title}" was not ${actionWords[notice.action]}: ${notice.detail} The queue has been refreshed.`}
      </AlertDescription>
      <AlertAction>{dismiss}</AlertAction>
    </Alert>
  );
}
