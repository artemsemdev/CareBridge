import { useId, useState } from "react";
import { MilestoneItem } from "@/features/care-management/care-plan/MilestoneItem";
import type { MilestoneAction } from "@/features/care-management/care-plan/MilestoneItem";
import { SkipMilestoneDialog } from "@/features/care-management/care-plan/SkipMilestoneDialog";
import { CarePlanProgress } from "@/features/care-management/components/CarePlanProgress";
import { carePlanStatusLabels } from "@/features/care-management/components/care-plan-status";
import {
  byDueDate,
  countMilestones,
  isOpen,
} from "@/features/care-management/components/milestones";
import type {
  CarePlanResponse,
  MilestoneResponse,
} from "@/shared/api/generated/care-management";

/** The milestone change in flight: which milestone, and whether it is being completed or skipped. */
export interface RunningChange {
  milestoneId: string;
  action: MilestoneAction;
}

interface CarePlanViewProps {
  plan: CarePlanResponse;
  /** Today's date (`yyyy-MM-dd`, UTC), which tells a due milestone from an overdue one. */
  today: string;
  /** The user may complete and skip milestones (`careplans.write`). */
  canChange: boolean;
  running?: RunningChange | undefined;
  onComplete: (milestone: MilestoneResponse) => Promise<void>;
  onSkip: (milestone: MilestoneResponse, reason: string) => Promise<void>;
}

/** Why an inactive plan's milestones are read-only. */
function inactiveNote(plan: CarePlanResponse): string | undefined {
  switch (plan.status) {
    case "active":
      return undefined;
    case "completed":
      return "Every milestone is resolved, so the plan is complete.";
    case "canceled":
      return `The plan was canceled, so its milestones no longer change.${plan.cancellationReason === null ? "" : ` Reason: ${plan.cancellationReason}`}`;
    case "draft":
      return "The plan is not active yet, so its milestones cannot change.";
  }
}

/**
 * A care plan: its template and status, its progress, and its milestones by due date, earliest first. While the plan
 * is active, a user who may change it (`careplans.write`) completes or skips each open milestone; skipping asks for a
 * reason first. The view only shows and asks: `CarePlanTab` sends the changes.
 */
export function CarePlanView({
  plan,
  today,
  canChange,
  running,
  onComplete,
  onSkip,
}: CarePlanViewProps) {
  const titleId = useId();
  const [skip, setSkip] = useState<{
    milestone: MilestoneResponse;
    open: boolean;
  }>();
  const note = inactiveNote(plan);
  const editable = canChange && note === undefined;

  function closeSkip() {
    setSkip((current) => current && { ...current, open: false });
  }

  return (
    <section aria-labelledby={titleId} className="flex flex-col gap-5">
      <div className="flex flex-col gap-1">
        <h2 id={titleId} className="text-xl font-semibold tracking-tight">
          Care plan
        </h2>
        <p className="text-sm text-muted-foreground">
          {carePlanStatusLabels[plan.status]} plan from the template{" "}
          <span className="font-mono">{plan.templateCode}</span>, version{" "}
          {plan.templateVersion}.
        </p>
      </div>
      <CarePlanProgress counts={countMilestones(plan.milestones)} />
      {note !== undefined && <p className="text-sm">{note}</p>}
      {note === undefined && !canChange && (
        <p className="text-sm text-muted-foreground">
          Your role can read this plan but not change it.
        </p>
      )}
      <ol aria-label="Milestones by due date" className="flex flex-col gap-3">
        {byDueDate(plan.milestones).map((milestone) => (
          <MilestoneItem
            key={milestone.id}
            milestone={milestone}
            today={today}
            actionable={editable && isOpen(milestone)}
            running={
              running?.milestoneId === milestone.id ? running.action : undefined
            }
            disabled={running !== undefined}
            onComplete={() => {
              void onComplete(milestone);
            }}
            onSkip={() => {
              setSkip({ milestone, open: true });
            }}
          />
        ))}
      </ol>
      <SkipMilestoneDialog
        milestone={skip?.milestone}
        open={skip?.open ?? false}
        onOpenChange={(open) => {
          if (!open) {
            closeSkip();
          }
        }}
        onSkip={async (reason) => {
          if (skip !== undefined) {
            await onSkip(skip.milestone, reason);
          }
          closeSkip();
        }}
      />
    </section>
  );
}
