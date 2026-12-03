import { ArrowRightIcon } from "lucide-react";
import { useId } from "react";
import { CarePlanProgress } from "@/features/care-management/components/CarePlanProgress";
import { carePlanStatusLabels } from "@/features/care-management/components/care-plan-status";
import { formatCalendarDate } from "@/features/care-management/components/format";
import { MilestoneStateBadge } from "@/features/care-management/components/MilestoneStateBadge";
import {
  countMilestones,
  milestoneState,
  nextOpenMilestone,
} from "@/features/care-management/components/milestones";
import type { CarePlanSummary } from "@/shared/api/generated/care-management";
import { Button } from "@/shared/ui/button";
import {
  Card,
  CardAction,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/shared/ui/card";

interface PlanProgressCardProps {
  /** The case's care plan as the case carries it, or `null` for a case without one. */
  plan: CarePlanSummary | null;
  /** Today's date (`yyyy-MM-dd`, UTC), which tells a due milestone from an overdue one. */
  today: string;
  /** Opens the Care plan tab. */
  onOpenCarePlan: () => void;
}

/**
 * The care plan at a glance on the Overview: its status, its progress and the next open milestone, read from the
 * case's own summary of the plan, so the Overview needs no second request.
 */
export function PlanProgressCard({
  plan,
  today,
  onOpenCarePlan,
}: PlanProgressCardProps) {
  const titleId = useId();
  const next = plan === null ? undefined : nextOpenMilestone(plan.milestones);

  return (
    <section aria-labelledby={titleId}>
      <Card className="h-full">
        <CardHeader>
          <CardTitle>
            <h2 id={titleId}>Care plan progress</h2>
          </CardTitle>
          <CardDescription>
            {plan === null
              ? "This case has no care plan."
              : `${carePlanStatusLabels[plan.status]} plan`}
          </CardDescription>
          {plan !== null && (
            <CardAction>
              <Button variant="outline" size="sm" onClick={onOpenCarePlan}>
                Open care plan
                <ArrowRightIcon aria-hidden="true" />
              </Button>
            </CardAction>
          )}
        </CardHeader>
        {plan !== null && (
          <CardContent className="flex flex-col gap-4">
            <CarePlanProgress counts={countMilestones(plan.milestones)} />
            <div className="flex flex-col gap-1 text-sm">
              <h3 className="text-muted-foreground">Next milestone</h3>
              {next === undefined ? (
                <p>None: every milestone is resolved.</p>
              ) : (
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-medium">{next.title}</span>
                  <MilestoneStateBadge state={milestoneState(next, today)} />
                  <span className="text-muted-foreground">
                    due{" "}
                    <time dateTime={next.dueDate}>
                      {formatCalendarDate(next.dueDate)}
                    </time>
                  </span>
                </div>
              )}
            </div>
          </CardContent>
        )}
      </Card>
    </section>
  );
}
