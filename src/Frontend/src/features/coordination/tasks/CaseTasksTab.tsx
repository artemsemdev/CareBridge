import { useQuery } from "@tanstack/react-query";
import { Link } from "@tanstack/react-router";
import { ClipboardCheckIcon, UserIcon } from "lucide-react";
import { useId } from "react";
import {
  caseTasksLimit,
  caseTasksQueryOptions,
} from "@/features/coordination/api/tasks";
import {
  TaskPriorityBadge,
  TaskStatusBadge,
} from "@/features/coordination/components/TaskBadges";
import { TaskDue } from "@/features/coordination/components/TaskDue";
import { assigneeLabel } from "@/features/coordination/tasks/task-actions";
import { taskTypeLabels } from "@/features/coordination/tasks/task-queue-search";
import { EmptyState } from "@/shared/states/EmptyState";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

export interface CaseTasksTabProps {
  caseId: string;
  /** The signed-in user's subject: their own tasks read "You". */
  subject: string;
}

/**
 * The Tasks tab of a case (#82), for `coordination.read`: the case's open, in-progress and deferred tasks
 * (`GET /v1/tasks?caseId=`), earliest due first, each with its priority, status, SLA and assignee. Each title opens the
 * task in the work queue's drawer, where its actions are; "Open in the work queue" shows every task of the case there.
 */
export function CaseTasksTab({ caseId, subject }: CaseTasksTabProps) {
  const headingId = useId();
  const query = useQuery(caseTasksQueryOptions(caseId));
  const queueSearch = { view: "team" as const, caseId };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id={headingId} className="text-lg font-semibold">
          Open tasks
        </h2>
        <Button variant="outline" asChild>
          <Link to="/tasks" search={queueSearch}>
            Open in the work queue
          </Link>
        </Button>
      </div>
      {query.isPending ? (
        <LoadingSkeleton variant="list" label="Loading the case's tasks…" />
      ) : query.isError ? (
        <ProblemDetailsAlert
          problem={toProblemDetails(query.error)}
          action={
            <Button
              variant="outline"
              size="sm"
              onClick={() => {
                void query.refetch();
              }}
            >
              Try again
            </Button>
          }
        />
      ) : query.data.items.length === 0 ? (
        <EmptyState
          icon={ClipboardCheckIcon}
          headingLevel={3}
          title="No open tasks"
          description="Tasks raised for this case by its alerts, or by a coordinator, appear here until they are done."
        />
      ) : (
        <>
          <ul className="flex flex-col divide-y rounded-lg border">
            {query.data.items.map((task) => (
              <li
                key={task.id}
                data-task-id={task.id}
                className="flex flex-col gap-1.5 p-4"
              >
                <div className="flex flex-wrap items-center gap-2">
                  <TaskPriorityBadge priority={task.priority} />
                  <TaskStatusBadge status={task.status} />
                  <span className="text-xs text-muted-foreground">
                    {taskTypeLabels[task.type]}
                  </span>
                </div>
                <h3 className="font-medium">
                  <Link
                    to="/tasks"
                    search={{ ...queueSearch, task: task.id }}
                    className="underline-offset-4 hover:underline focus-visible:underline"
                  >
                    {task.title}
                  </Link>
                </h3>
                <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
                  <TaskDue task={task} />
                  <span className="inline-flex items-center gap-1 text-xs text-muted-foreground">
                    <UserIcon aria-hidden="true" className="size-3.5" />
                    <span className="sr-only">Assignee: </span>
                    {assigneeLabel(task.assigneeId, subject)}
                  </span>
                </div>
              </li>
            ))}
          </ul>
          {query.data.hasMore && (
            <p className="text-sm text-muted-foreground">
              Showing the first {String(caseTasksLimit)} tasks: the work queue
              has the rest.
            </p>
          )}
        </>
      )}
    </section>
  );
}
