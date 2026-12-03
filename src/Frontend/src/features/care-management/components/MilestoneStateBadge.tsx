import { CalendarClockIcon, SkipForwardIcon } from "lucide-react";
import { milestoneStateLabels } from "@/features/care-management/components/milestones";
import type { MilestoneState } from "@/features/care-management/components/milestones";
import { Badge } from "@/shared/ui/badge";
import { StatusBadge } from "@/shared/ui/status-badge";
import type { StatusTone } from "@/shared/ui/status-badge";

const tones: Partial<Record<MilestoneState, StatusTone>> = {
  due: "medium",
  overdue: "high",
  missed: "critical",
  completed: "success",
};

/**
 * A milestone's state as a badge with its label. The states that need attention get a status tone with its icon,
 * from due (medium) to overdue (high) to missed (critical, solid), so they never depend on color alone. Upcoming and
 * skipped milestones need none, so they get a neutral outline badge with their own icon.
 */
export function MilestoneStateBadge({ state }: { state: MilestoneState }) {
  const label = milestoneStateLabels[state];
  const tone = tones[state];
  if (tone !== undefined) {
    return <StatusBadge tone={tone}>{label}</StatusBadge>;
  }
  const Icon = state === "skipped" ? SkipForwardIcon : CalendarClockIcon;
  return (
    <Badge variant="outline">
      <Icon aria-hidden="true" />
      {label}
    </Badge>
  );
}
