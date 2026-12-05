import { ApiError } from "@/shared/api";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

/**
 * A failed request for the Error stories: the API answered 503 with problem details, as the BFF passes them on. The
 * trace ID is the W3C Trace Context example (synthetic), so the screenshots never change.
 */
export const unavailableError = new ApiError({
  status: 503,
  title: "Service Unavailable",
  traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
});

interface FailedRequestProps {
  error?: unknown;
  onRetry?: () => void;
}

/**
 * What a page shows in place of its list, table or cards when the request for them failed: the problem details
 * (`role="alert"`) with "Try again", which refetches. The pages render exactly this (CaseListPage, TaskQueuePage,
 * AlertQueuePage, CaseAppointmentsTab, ...); the Error stories of their components use it to show the same state.
 */
export function FailedRequest({
  error = unavailableError,
  onRetry,
}: FailedRequestProps) {
  return (
    <ProblemDetailsAlert
      problem={toProblemDetails(error)}
      action={
        <Button variant="outline" size="sm" onClick={onRetry}>
          Try again
        </Button>
      }
    />
  );
}
