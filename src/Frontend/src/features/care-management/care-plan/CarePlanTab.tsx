import { useQuery } from "@tanstack/react-query";
import { ClipboardListIcon, RefreshCwIcon, XIcon } from "lucide-react";
import { carePlanQueryOptions } from "@/features/care-management/api/care-plan";
import { CarePlanView } from "@/features/care-management/care-plan/CarePlanView";
import { useMilestoneActions } from "@/features/care-management/care-plan/use-milestone-actions";
import type { MilestoneActionNotice } from "@/features/care-management/care-plan/use-milestone-actions";
import { EmptyState } from "@/shared/states/EmptyState";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import {
  Alert,
  AlertAction,
  AlertDescription,
  AlertTitle,
} from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";

interface CarePlanTabProps {
  caseId: string;
  /** The case has a care plan; without one the tab says so and asks the API for nothing. */
  hasPlan: boolean;
  /** The user may complete and skip milestones (`careplans.write`). */
  canChange: boolean;
  /** Today's date (`yyyy-MM-dd`, UTC). */
  today: string;
}

/**
 * The Care plan tab of a case: the plan with its ETag (`GET /v1/cases/{id}/care-plan`), shown by `CarePlanView`, and
 * the milestone changes, sent with `If-Match` (`useMilestoneActions`). A failed change leaves a notice above the plan:
 * a `412` says the plan was reloaded and the change can be retried, anything else shows the API's problem details.
 */
export function CarePlanTab({
  caseId,
  hasPlan,
  canChange,
  today,
}: CarePlanTabProps) {
  const query = useQuery({ ...carePlanQueryOptions(caseId), enabled: hasPlan });
  const actions = useMilestoneActions(caseId, query.data);

  if (!hasPlan) {
    return (
      <EmptyState
        icon={ClipboardListIcon}
        title="No care plan"
        description="This case has no care plan, so it has no milestones."
      />
    );
  }
  if (query.isPending) {
    return <LoadingSkeleton variant="list" label="Loading the care plan…" />;
  }
  if (query.isError) {
    return (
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
    );
  }

  return (
    <div className="flex flex-col gap-4">
      {actions.notice !== undefined && (
        <ChangeNotice
          notice={actions.notice}
          onDismiss={actions.dismissNotice}
        />
      )}
      <CarePlanView
        plan={query.data.data}
        today={today}
        canChange={canChange}
        running={actions.running}
        onComplete={actions.complete}
        onSkip={actions.skip}
      />
    </div>
  );
}

function ChangeNotice({
  notice,
  onDismiss,
}: {
  notice: MilestoneActionNotice;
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
  return (
    <Alert role="status">
      <RefreshCwIcon aria-hidden="true" />
      <AlertTitle>The care plan changed</AlertTitle>
      <AlertDescription>
        Someone changed this plan since you opened it, so your change was not
        made. The plan below is up to date: check the milestone and try again.
      </AlertDescription>
      <AlertAction>{dismiss}</AlertAction>
    </Alert>
  );
}
