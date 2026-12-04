import { Link } from "@tanstack/react-router";
import { TaskDue } from "@/features/coordination/components/TaskDue";
import {
  assigneeLabel,
  cardActions,
} from "@/features/coordination/tasks/task-actions";
import { taskTypeLabels } from "@/features/coordination/tasks/task-queue-search";
import { useTaskRow } from "@/features/coordination/tasks/task-row-context";
import { TaskActionButtons } from "@/features/coordination/tasks/TaskActionButtons";
import type { TaskResponse } from "@/shared/api/generated/coordination";

// The table's cells (task-columns.tsx). Each control's name is its visible text, then the task's title, so a list of
// links and buttons tells the tasks apart (WCAG 2.5.3).

/** The title, a link that opens the drawer (`?task=<id>`), and the type. */
export function TaskTitleCell({ task }: { task: TaskResponse }) {
  const { search } = useTaskRow();
  return (
    <div className="flex min-w-48 flex-col gap-0.5 whitespace-normal">
      <Link
        to="/tasks"
        search={{ ...search, task: task.id }}
        className="font-medium text-foreground underline-offset-4 hover:underline focus-visible:underline"
      >
        {task.title}
      </Link>
      <span className="text-xs text-muted-foreground">
        {taskTypeLabels[task.type]}
      </span>
    </div>
  );
}

export function TaskDueCell({ task }: { task: TaskResponse }) {
  return <TaskDue task={task} compact />;
}

export function TaskAssigneeCell({ task }: { task: TaskResponse }) {
  const { abilities } = useTaskRow();
  return (
    <span className="text-sm">
      {assigneeLabel(task.assigneeId, abilities.subject)}
    </span>
  );
}

/** The task's case, on its Tasks tab. */
export function TaskCaseCell({ task }: { task: TaskResponse }) {
  return (
    <Link
      to="/cases/$caseId"
      params={{ caseId: task.caseId }}
      search={{ tab: "tasks" }}
      aria-label={`View case: ${task.title}`}
      className="font-medium whitespace-nowrap text-primary underline-offset-4 hover:underline focus-visible:underline"
    >
      View case
    </Link>
  );
}

export function TaskActionsCell({ task }: { task: TaskResponse }) {
  const { pending, abilities, onAction, onAssignToMe } = useTaskRow();
  return (
    <div className="flex justify-end">
      <TaskActionButtons
        task={task}
        only={cardActions}
        abilities={abilities}
        running={pending?.has(task.id) ?? false}
        onAction={onAction}
        onAssignToMe={onAssignToMe}
      />
    </div>
  );
}
