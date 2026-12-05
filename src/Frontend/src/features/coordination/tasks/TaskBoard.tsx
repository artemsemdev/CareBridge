import { useId } from "react";
import { taskStatusLabels } from "@/features/coordination/tasks/task-queue-search";
import { TaskCard } from "@/features/coordination/tasks/TaskCard";
import type { TaskCardProps } from "@/features/coordination/tasks/TaskCard";
import type { ProblemDetails } from "@/shared/api/problem-details";
import type {
  CareTaskStatus,
  TaskResponse,
} from "@/shared/api/generated/coordination";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

/**
 * One column of the board: the tasks of one status as the API pages them (its own query, `status=<status>`), so a
 * status with many tasks never pushes another status's tasks off the board (#305).
 */
export interface TaskBoardColumn {
  status: CareTaskStatus;
  /** The column's tasks read so far, in the API's order (earliest due first). */
  tasks: readonly TaskResponse[];
  /** The API has more tasks of this status: the count reads "25+" and the column ends with "Load more". */
  hasMore: boolean;
  /** The first page is being read (a status just added to the filter): no count yet. */
  loading?: boolean;
  /** The next page is being read. */
  loadingMore?: boolean;
  /** Reads the column's next page. */
  onLoadMore: () => void;
  /** Reading the next page failed. */
  loadMoreProblem?: ProblemDetails;
}

export interface TaskBoardProps extends Omit<TaskCardProps, "task"> {
  /** The columns, one per status the filter shows, in the filter's order. */
  columns: readonly TaskBoardColumn[];
  /** The rows are being replaced (new filters): the board is marked busy. */
  busy?: boolean;
}

function BoardColumn({
  column,
  cardProps,
}: {
  column: TaskBoardColumn;
  cardProps: Omit<TaskCardProps, "task">;
}) {
  const headingId = useId();
  const { status, tasks, hasMore } = column;
  const label = taskStatusLabels[status];
  return (
    <section
      aria-labelledby={headingId}
      data-status={status}
      className="flex min-w-64 flex-1 flex-col gap-3 rounded-lg bg-muted/40 p-3"
    >
      <h2 id={headingId} className="text-sm font-semibold">
        {label}
        {column.loading !== true && (
          <>
            {" "}
            <span className="font-normal text-muted-foreground">
              ({tasks.length}
              {hasMore && "+"})
            </span>
          </>
        )}
      </h2>
      {column.loading === true ? (
        <p className="text-sm text-muted-foreground">Loading tasks…</p>
      ) : tasks.length === 0 ? (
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
      {hasMore && (
        <Button
          variant="outline"
          size="sm"
          aria-label={`Load more: ${label}`}
          disabled={column.loadingMore === true}
          onClick={column.onLoadMore}
        >
          {column.loadingMore === true ? "Loading more…" : "Load more"}
        </Button>
      )}
      {column.loadMoreProblem !== undefined && (
        <ProblemDetailsAlert problem={column.loadMoreProblem} />
      )}
    </section>
  );
}

/**
 * The queue as a board: one column per status the filter shows (open, in progress and deferred by default; completed
 * and canceled only when chosen), each a section headed by its status and count, its cards in the API's order. Each
 * column pages on its own ("Load more" at its end, "25+" in its count while there is more). There is no drag and drop:
 * a card's buttons and the drawer change a task's status, with the keyboard as with a pointer.
 */
export function TaskBoard({ columns, busy, ...cardProps }: TaskBoardProps) {
  return (
    <div
      aria-busy={busy === true || undefined}
      className="flex flex-col gap-4 lg:flex-row lg:items-start"
    >
      {columns.map((column) => (
        <BoardColumn
          key={column.status}
          column={column}
          cardProps={cardProps}
        />
      ))}
    </div>
  );
}
