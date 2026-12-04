import { InfoIcon, RefreshCwIcon, XIcon } from "lucide-react";
import type {
  TaskChangeKind,
  TaskNotice,
} from "@/features/coordination/tasks/use-task-actions";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import {
  Alert,
  AlertAction,
  AlertDescription,
  AlertTitle,
} from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";

const changeWords: Record<TaskChangeKind, string> = {
  start: "started",
  complete: "completed",
  defer: "deferred",
  reopen: "reopened",
  cancel: "canceled",
  assign: "assigned",
};

/**
 * The outcome of a failed task change, as a status (read politely, once): the task changed elsewhere (`412`), the
 * change is no longer allowed (`409`, or an assignment rule's `403`), or the API's problem. The tasks shown are already
 * up to date when it shows.
 */
export function TaskNoticeAlert({
  notice,
  onDismiss,
}: {
  notice: TaskNotice;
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
        {stale ? "The task changed" : "The change was not allowed"}
      </AlertTitle>
      <AlertDescription>
        {stale
          ? `Someone changed "${notice.title}" since it was loaded, so it was not ${changeWords[notice.change]}. It has been refreshed: check it and try again.`
          : `"${notice.title}" was not ${changeWords[notice.change]}: ${notice.detail} It has been refreshed.`}
      </AlertDescription>
      <AlertAction>{dismiss}</AlertAction>
    </Alert>
  );
}
