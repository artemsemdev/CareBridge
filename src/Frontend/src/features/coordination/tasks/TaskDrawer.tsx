import { useQuery } from "@tanstack/react-query";
import { useEffect, useRef, useState } from "react";
import { taskQueryOptions } from "@/features/coordination/api/tasks";
import {
  taskPriorityLabels,
  taskTypeLabels,
} from "@/features/coordination/tasks/task-queue-search";
import type { TaskAbilities } from "@/features/coordination/tasks/task-actions";
import { AssignTaskDialog } from "@/features/coordination/tasks/AssignTaskDialog";
import { TaskDetails } from "@/features/coordination/tasks/TaskDetails";
import { TaskNoticeAlert } from "@/features/coordination/tasks/TaskNoticeAlert";
import { useTaskActions } from "@/features/coordination/tasks/use-task-actions";
import { isApiError } from "@/shared/api";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from "@/shared/ui/sheet";

interface TaskDrawerProps {
  /** The task open in the drawer (the address's `task`), or `undefined` when it is closed. */
  taskId: string | undefined;
  abilities: TaskAbilities;
  /** The assignees the queue has loaded, as suggestions for "Assign to someone else". */
  knownAssignees: readonly string[];
  /** Closes the drawer: the page removes `task` from the address. */
  onClose: () => void;
}

/** Moves the focus back to the task's link in the queue, if it is on screen, when the drawer closes. */
function focusTaskLink(id: string | undefined) {
  if (id !== undefined) {
    document.querySelector<HTMLElement>(`[data-task-id="${id}"] a`)?.focus();
  }
}

/**
 * The task drawer (#82): a sheet over the queue, open while the address names a task (`/tasks?task=<id>`), so it is a
 * deep link that survives a reload. It reads the task with its ETag (`GET /v1/tasks/{id}`), and every change sends that
 * ETag in `If-Match`; on `412` the task is read again and the drawer says so, a `409` or an assignment rule's `403`
 * says why the change was refused. Escape, the close button or a click outside closes it, and the focus returns to
 * the task in the queue.
 */
export function TaskDrawer({
  taskId,
  abilities,
  knownAssignees,
  onClose,
}: TaskDrawerProps) {
  const query = useQuery({
    ...taskQueryOptions(taskId ?? ""),
    enabled: taskId !== undefined,
  });
  const actions = useTaskActions();
  const [assigning, setAssigning] = useState(false);
  // The address has lost the task by the time the sheet hands the focus back: remember which one was open.
  const lastTaskId = useRef(taskId);
  useEffect(() => {
    if (taskId !== undefined) {
      lastTaskId.current = taskId;
    }
  }, [taskId]);
  const versioned = query.data;
  const task = versioned?.data;
  const etag = versioned?.etag ?? task?.etag;

  return (
    <Sheet
      open={taskId !== undefined}
      onOpenChange={(open) => {
        if (!open) {
          actions.dismissNotice();
          onClose();
        }
      }}
    >
      <SheetContent
        className="overflow-y-auto sm:max-w-lg"
        onCloseAutoFocus={(event) => {
          event.preventDefault();
          focusTaskLink(lastTaskId.current);
        }}
      >
        <SheetHeader>
          <SheetTitle>{task?.title ?? "Task"}</SheetTitle>
          <SheetDescription>
            {task === undefined
              ? "The task's details, its SLA and what you can do with it."
              : `${taskTypeLabels[task.type]} · ${taskPriorityLabels[task.priority]} priority`}
          </SheetDescription>
        </SheetHeader>
        <div className="px-4 pb-4">
          {query.isPending ? (
            <LoadingSkeleton
              variant="list"
              rows={4}
              label="Loading the task…"
            />
          ) : query.isError ? (
            <ProblemDetailsAlert
              problem={
                isApiError(query.error) && query.error.status === 404
                  ? {
                      title: "Task not found",
                      status: 404,
                      detail:
                        "There is no task with this ID. It may have been mistyped.",
                    }
                  : toProblemDetails(query.error)
              }
            />
          ) : task !== undefined ? (
            <TaskDetails
              task={task}
              abilities={abilities}
              running={actions.pending.has(task.id)}
              notice={
                actions.notice === undefined ? undefined : (
                  <TaskNoticeAlert
                    notice={actions.notice}
                    onDismiss={actions.dismissNotice}
                  />
                )
              }
              onAction={(current, action) => {
                void actions.act(current, action, etag);
              }}
              onAssignToMe={(current) => {
                void actions.assign(current, abilities.subject, etag);
              }}
              onAssignOther={() => {
                setAssigning(true);
              }}
            />
          ) : null}
        </div>
        <AssignTaskDialog
          title={task?.title}
          open={assigning}
          onOpenChange={setAssigning}
          knownAssignees={knownAssignees}
          onAssign={async (assigneeId) => {
            if (task !== undefined) {
              await actions.assign(task, assigneeId, etag);
            }
            setAssigning(false);
          }}
        />
      </SheetContent>
    </Sheet>
  );
}
