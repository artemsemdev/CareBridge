import { Link } from "@tanstack/react-router";
import { cn } from "cn";
import { UserIcon } from "lucide-react";
import { useId } from "react";
import { TaskPriorityBadge } from "@/features/coordination/components/TaskBadges";
import { TaskDue } from "@/features/coordination/components/TaskDue";
import {
  assigneeLabel,
  cardActions,
} from "@/features/coordination/tasks/task-actions";
import type { TaskQueueSearch } from "@/features/coordination/tasks/task-queue-search";
import { taskTypeLabels } from "@/features/coordination/tasks/task-queue-search";
import { TaskActionButtons } from "@/features/coordination/tasks/TaskActionButtons";
import type { TaskActionButtonsProps } from "@/features/coordination/tasks/TaskActionButtons";
import type { TaskResponse } from "@/shared/api/generated/coordination";

export interface TaskCardProps extends Omit<
  TaskActionButtonsProps,
  "task" | "only" | "running"
> {
  task: TaskResponse;
  /** The queue's search params: the title links to the same queue with the task open in the drawer. */
  search: TaskQueueSearch;
  pending?: ReadonlySet<string>;
}

/**
 * One task on the board: its title (a link that opens the drawer, `?task=<id>`), priority, type, SLA and assignee,
 * and the actions that move it on. An article named by its title, so a screen reader can move from card to card.
 */
export function TaskCard({ task, search, pending, ...actions }: TaskCardProps) {
  const titleId = useId();
  return (
    <article
      aria-labelledby={titleId}
      data-task-id={task.id}
      className={cn(
        "flex flex-col gap-2 rounded-lg border bg-card p-3 text-card-foreground shadow-xs",
        task.overdue && "border-status-critical/60",
      )}
    >
      <div className="flex flex-wrap items-center gap-2">
        <TaskPriorityBadge priority={task.priority} />
        <span className="text-xs text-muted-foreground">
          {taskTypeLabels[task.type]}
        </span>
      </div>
      <h3 id={titleId} className="text-sm leading-snug font-medium">
        <Link
          to="/tasks"
          search={{ ...search, task: task.id }}
          className="text-foreground underline-offset-4 hover:underline focus-visible:underline"
        >
          {task.title}
        </Link>
      </h3>
      <TaskDue task={task} compact />
      <p className="inline-flex items-center gap-1 text-xs text-muted-foreground">
        <UserIcon aria-hidden="true" className="size-3.5" />
        <span>
          <span className="sr-only">Assignee: </span>
          {assigneeLabel(task.assigneeId, actions.abilities.subject)}
        </span>
      </p>
      <TaskActionButtons
        task={task}
        only={cardActions}
        running={pending?.has(task.id) ?? false}
        {...actions}
      />
    </article>
  );
}
