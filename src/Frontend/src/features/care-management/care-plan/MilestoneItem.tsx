import { CheckIcon, SkipForwardIcon } from "lucide-react";
import { formatCalendarDate } from "@/features/care-management/components/format";
import { MilestoneStateBadge } from "@/features/care-management/components/MilestoneStateBadge";
import {
  milestoneKindLabels,
  milestoneState,
} from "@/features/care-management/components/milestones";
import type {
  MilestoneResponse,
  MilestoneSourceKind,
} from "@/shared/api/generated/care-management";
import { Button } from "@/shared/ui/button";

const completedBy: Record<MilestoneSourceKind, string> = {
  manual: "by a coordinator",
  task: "by a task",
  appointment: "by an appointment",
};

/** How a resolved milestone was resolved, in one sentence; nothing for an open one. */
function resolution(milestone: MilestoneResponse): string | undefined {
  const on =
    milestone.resolvedAt === null
      ? ""
      : ` on ${formatCalendarDate(milestone.resolvedAt)}`;
  switch (milestone.status) {
    case "completed":
      return `Completed${on}${milestone.completedBy === null ? "" : ` ${completedBy[milestone.completedBy.kind]}`}.`;
    case "skipped":
      return `Skipped${on}: ${milestone.skipReason ?? "no reason given"}`;
    case "missed":
      return `Missed${on}: not completed within the grace period.`;
    default:
      return undefined;
  }
}

export type MilestoneAction = "complete" | "skip";

interface MilestoneItemProps {
  milestone: MilestoneResponse;
  /** Today's date (`yyyy-MM-dd`, UTC). */
  today: string;
  /** Shows Complete and Skip: the user may change the plan, the plan is active and the milestone open. */
  actionable: boolean;
  /** The action running on this milestone, if any. */
  running: MilestoneAction | undefined;
  /** Another change of the plan is running: the actions wait for it. */
  disabled: boolean;
  onComplete: () => void;
  onSkip: () => void;
}

/**
 * One milestone of a care plan: its title, kind and due date, its state badge (upcoming, due, overdue, completed,
 * skipped, missed), how it was resolved, and, while it is open, Complete and Skip. Each button's accessible name starts
 * with its visible label and ends with the milestone's title, so a screen reader's list of buttons tells them apart.
 */
export function MilestoneItem({
  milestone,
  today,
  actionable,
  running,
  disabled,
  onComplete,
  onSkip,
}: MilestoneItemProps) {
  const resolved = resolution(milestone);
  const completeLabel = running === "complete" ? "Completing…" : "Complete";
  const skipLabel = running === "skip" ? "Skipping…" : "Skip";
  return (
    <li className="flex flex-col gap-3 rounded-lg border bg-card p-4 sm:flex-row sm:items-start sm:justify-between">
      <div className="flex min-w-0 flex-col gap-1">
        <div className="flex flex-wrap items-center gap-2">
          <h3 className="font-medium">{milestone.title}</h3>
          <MilestoneStateBadge state={milestoneState(milestone, today)} />
        </div>
        <p className="text-sm text-muted-foreground">
          {milestoneKindLabels[milestone.kind]} · due{" "}
          <time dateTime={milestone.dueDate}>
            {formatCalendarDate(milestone.dueDate)}
          </time>
        </p>
        {resolved !== undefined && <p className="text-sm">{resolved}</p>}
      </div>
      {actionable && (
        <div className="flex shrink-0 gap-2">
          <Button
            size="sm"
            aria-label={`${completeLabel} ${milestone.title}`}
            disabled={disabled}
            onClick={onComplete}
          >
            <CheckIcon aria-hidden="true" />
            {completeLabel}
          </Button>
          <Button
            size="sm"
            variant="outline"
            aria-label={`${skipLabel} ${milestone.title}`}
            disabled={disabled}
            onClick={onSkip}
          >
            <SkipForwardIcon aria-hidden="true" />
            {skipLabel}
          </Button>
        </div>
      )}
    </li>
  );
}
