import { RefreshCwIcon, XIcon } from "lucide-react";
import type { CaseTransitionNotice } from "@/features/care-management/overview/use-case-transition";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import {
  Alert,
  AlertAction,
  AlertDescription,
  AlertTitle,
} from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";

interface CaseChangeNoticeProps {
  notice: CaseTransitionNotice;
  onDismiss: () => void;
}

/**
 * Why the last status change was not made. A `412` is a status, not an alert: the case was reloaded and the user can
 * retry on it. Anything else (a `409` for a change the status no longer allows, for example) shows the API's problem.
 */
export function CaseChangeNotice({ notice, onDismiss }: CaseChangeNoticeProps) {
  const dismiss = (
    <Button variant="ghost" size="icon-sm" onClick={onDismiss}>
      <XIcon aria-hidden="true" />
      <span className="sr-only">Dismiss</span>
    </Button>
  );
  if (notice.kind === "problem") {
    return <ProblemDetailsAlert problem={notice.problem} action={dismiss} />;
  }
  return (
    <Alert role="status">
      <RefreshCwIcon aria-hidden="true" />
      <AlertTitle>The case changed</AlertTitle>
      <AlertDescription>
        Someone changed this case since you opened it, so your change was not
        made. The case is up to date now: check its status and try again.
      </AlertDescription>
      <AlertAction>{dismiss}</AlertAction>
    </Alert>
  );
}
