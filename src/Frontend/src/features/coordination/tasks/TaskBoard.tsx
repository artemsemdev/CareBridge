import { useId } from "react";
import {
  parseTaskStatuses,
  taskStatusLabels,
} from "@/features/coordination/tasks/task-queue-search";
import { TaskCard } from "@/features/coordination/tasks/TaskCard";
import type { TaskCardProps } from "@/features/coordination/tasks/TaskCard";
import type {
  CareTaskStatus,
  TaskResponse,
} from "@/shared/api/generated/coordination";

export interface TaskBoardProps extends Omit<TaskCardProps, "task"> {
  /** The tasks, in the API's order (earliest due first): each column keeps it. */
  tasks: readonly TaskResponse[];
  /** The rows are being replaced (new filters): the board is marked busy. */
  busy?: boolean;
}

function BoardColumn({
  status,
  tasks,
  cardProps,
}: {
  status: CareTaskStatus;
  tasks: readonly TaskResponse[];
  cardProps: Omit<TaskCardProps, "task">;
}) {
  const headingId = useId();
  return (
    <section
      aria-labelledby={headingId}
      data-status={status}
      className="flex min-w-64 flex-1 flex-col gap-3 rounded-lg bg-muted/40 p-3"
    >
      <h2 id={headingId} className="text-sm font-semibold">
        {taskStatusLabels[status]}{" "}
        <span className="font-normal text-muted-foreground">
          ({tasks.length})
        </span>
      </h2>
      {tasks.length === 0 ? (
        <p className="text-sm text-muted-foreground">No tasks</p>
      ) : (
        <ul className="flex flex-col gap-3">
          {tasks.map((task) => (
            <li key={task.id}>
              <TaskCard task={task} {...cardProps} />
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

/**
 * The queue as a board: one column per status the filter shows (open, in progress and deferred by default; completed
 * and canceled only when chosen), each a section headed by its status and count, its cards in the API's order. There is
 * no drag and drop: a card's buttons and the drawer change a task's status, with the keyboard as with a pointer.
 */
export function TaskBoard({ tasks, busy, ...cardProps }: TaskBoardProps) {
  const columns = parseTaskStatuses(cardProps.search.status);
  return (
    <div
      aria-busy={busy === true || undefined}
      className="flex flex-col gap-4 lg:flex-row lg:items-start"
    >
      {columns.map((status) => (
        <BoardColumn
          key={status}
          status={status}
          tasks={tasks.filter((task) => task.status === status)}
          cardProps={cardProps}
        />
      ))}
    </div>
  );
}
