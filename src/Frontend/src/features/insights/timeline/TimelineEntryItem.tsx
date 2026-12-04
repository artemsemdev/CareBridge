import {
  ActivityIcon,
  BellIcon,
  CalendarDaysIcon,
  ClipboardListIcon,
  FolderHeartIcon,
  ListChecksIcon,
  SirenIcon,
} from "lucide-react";
import type { LucideIcon } from "lucide-react";
import { timelineCategoryNames } from "@/features/insights/timeline/timeline-categories";
import { formatEntryTime } from "@/features/insights/timeline/timeline-days";
import type {
  AlertSeverity,
  TimelineCategory,
  TimelineEntry,
} from "@/shared/api/generated/insights";
import { StatusBadge } from "@/shared/ui/status-badge";
import type { StatusTone } from "@/shared/ui/status-badge";

const categoryIcons: Record<TimelineCategory, LucideIcon> = {
  case: FolderHeartIcon,
  carePlan: ListChecksIcon,
  observation: ActivityIcon,
  alert: SirenIcon,
  task: ClipboardListIcon,
  appointment: CalendarDaysIcon,
  notification: BellIcon,
};

type Severity = NonNullable<AlertSeverity>;

const severities: Record<Severity, { tone: StatusTone; label: string }> = {
  critical: { tone: "critical", label: "Critical" },
  high: { tone: "high", label: "High" },
  medium: { tone: "medium", label: "Medium" },
  low: { tone: "info", label: "Low" },
};

/**
 * One event of the timeline: when (UTC), what kind, the alert's severity and the API's PHI-free summary. The category
 * and the severity are words with an icon, never colour alone; a screen reader hears them in that order.
 */
export function TimelineEntryItem({ entry }: { entry: TimelineEntry }) {
  const Icon = categoryIcons[entry.category];
  const severity =
    entry.severity === null || entry.severity === undefined
      ? undefined
      : severities[entry.severity];
  return (
    <li
      data-timeline-entry={entry.eventId}
      data-category={entry.category}
      className="flex gap-3 p-3"
    >
      <span
        aria-hidden="true"
        className="mt-0.5 flex size-7 shrink-0 items-center justify-center rounded-full border bg-muted text-muted-foreground"
      >
        <Icon className="size-3.5" />
      </span>
      <div className="flex min-w-0 flex-col gap-1">
        <div className="flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted-foreground">
          <time dateTime={entry.occurredAt} className="tabular-nums">
            {formatEntryTime(entry.occurredAt)}
          </time>
          <span aria-hidden="true">·</span>
          <span className="font-medium text-foreground">
            {timelineCategoryNames[entry.category]}
          </span>
          {severity !== undefined && (
            <StatusBadge tone={severity.tone}>
              <span className="sr-only">Severity: </span>
              {severity.label}
            </StatusBadge>
          )}
        </div>
        <p className="text-sm break-words">{entry.summary}</p>
      </div>
    </li>
  );
}
