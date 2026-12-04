import { cn } from "cn";
import { AlarmClockIcon, CalendarClockIcon, TimerIcon } from "lucide-react";
import { taskDueState } from "@/features/coordination/components/due";
import { formatUtcTime } from "@/features/coordination/components/format";
import { useMinuteClock } from "@/shared/hooks/use-minute-clock";
import type { TaskResponse } from "@/shared/api/generated/coordination";

const icons = {
  overdue: AlarmClockIcon,
  dueSoon: TimerIcon,
  due: CalendarClockIcon,
  closed: CalendarClockIcon,
};

/**
 * A task's SLA: "Overdue by 2 h" (critical colour, an alarm clock), "Due in 45 min" within the due-soon window (a
 * timer), "Due in 3 days", each in words with its own icon, so it never depends on colour; the exact time in UTC
 * follows, or (`compact`) is the `<time>`'s title. The text follows the clock once a minute, without announcing
 * anything: it is plain text, not a live region, read when the user reaches it.
 */
export function TaskDue({
  task,
  compact = false,
}: {
  task: Pick<TaskResponse, "dueAt" | "overdue" | "status">;
  compact?: boolean;
}) {
  const now = useMinuteClock();
  const state = taskDueState(task, now);
  const Icon = icons[state.kind];
  const exact = formatUtcTime(task.dueAt);
  return (
    <span
      data-due={state.kind}
      className={cn(
        "inline-flex flex-wrap items-center gap-1 text-xs",
        state.kind === "overdue" && "font-semibold text-status-critical",
        state.kind === "dueSoon" && "font-medium text-status-high",
        (state.kind === "due" || state.kind === "closed") &&
          "text-muted-foreground",
      )}
    >
      <Icon aria-hidden="true" className="size-3.5 shrink-0" />
      {state.kind === "closed" ? (
        <>
          Was due <time dateTime={task.dueAt}>{exact}</time>
        </>
      ) : compact ? (
        <time dateTime={task.dueAt} title={exact}>
          {state.text}
        </time>
      ) : (
        <>
          <span>{state.text}</span>
          <time
            dateTime={task.dueAt}
            className="font-normal text-muted-foreground"
          >
            ({exact})
          </time>
        </>
      )}
    </span>
  );
}
