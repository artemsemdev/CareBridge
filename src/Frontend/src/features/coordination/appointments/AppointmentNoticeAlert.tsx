import { InfoIcon, RefreshCwIcon, XIcon } from "lucide-react";
import type { AppointmentAction } from "@/features/coordination/api/appointments";
import type { AppointmentNotice } from "@/features/coordination/appointments/use-appointment-actions";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import {
  Alert,
  AlertAction,
  AlertDescription,
  AlertTitle,
} from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";

const actionWords: Record<AppointmentAction, string> = {
  book: "booked",
  complete: "completed",
  markNoShow: "marked a no-show",
  cancel: "canceled",
};

/**
 * The outcome of a failed appointment change, as a status (read politely, once): the appointment changed elsewhere
 * (`412`), the change is no longer allowed (`409`: its status, or a start that has passed), or the API's problem. The
 * list is already up to date when it shows.
 */
export function AppointmentNoticeAlert({
  notice,
  onDismiss,
}: {
  notice: AppointmentNotice;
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
  const stale = notice.kind === "stale";
  return (
    <Alert role="status">
      {stale ? (
        <RefreshCwIcon aria-hidden="true" />
      ) : (
        <InfoIcon aria-hidden="true" />
      )}
      <AlertTitle>
        {stale ? "The appointment changed" : "The change was not allowed"}
      </AlertTitle>
      <AlertDescription>
        {stale
          ? `Someone changed "${notice.name}" since it was loaded, so it was not ${actionWords[notice.action]}. The list has been refreshed: check it and try again.`
          : `"${notice.name}" was not ${actionWords[notice.action]}: ${notice.detail} The list has been refreshed.`}
      </AlertDescription>
      <AlertAction>{dismiss}</AlertAction>
    </Alert>
  );
}
