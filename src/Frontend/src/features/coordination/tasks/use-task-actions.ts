import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { toast } from "sonner";
import {
  assignTaskMutationOptions,
  isStaleTaskError,
  taskTransitionMutationOptions,
} from "@/features/coordination/api/tasks";
import type { TaskAction } from "@/features/coordination/api/tasks";
import { taskActionDone } from "@/features/coordination/tasks/task-actions";
import { isApiError } from "@/shared/api";
import type { ProblemDetails } from "@/shared/api";
import type { TaskResponse } from "@/shared/api/generated/coordination";
import { toProblemDetails } from "@/shared/states/problem";

/** What a change is, for the notice: one of the lifecycle actions, or an assignment. */
export type TaskChangeKind = TaskAction | "assign";

/**
 * What the last failed change leaves on screen, after the tasks have been read again: `stale` when the task changed
 * since it was read (`412`), `refused` when its status or an assignment rule no longer allows the change (`409`, or
 * `403` with the rule), or the API's problem.
 */
export type TaskNotice =
  | { kind: "stale"; change: TaskChangeKind; title: string }
  | { kind: "refused"; change: TaskChangeKind; title: string; detail: string }
  | { kind: "problem"; problem: ProblemDetails };

/**
 * The changes of a task (`coordination.write`, `coordination.assign`), each over the version the user saw (the task's
 * `etag`, in `If-Match`). Success is a toast; whatever happens every task query is read again (`api/tasks.ts`). A
 * failure becomes a notice instead of a thrown error, so the queue and the drawer stay usable: the actions never
 * reject, and resolve to `true` when the change was made. `pending` holds the tasks with a change running.
 */
export function useTaskActions() {
  const queryClient = useQueryClient();
  const transition = useMutation(taskTransitionMutationOptions(queryClient));
  const assign = useMutation(assignTaskMutationOptions(queryClient));
  const [notice, setNotice] = useState<TaskNotice>();
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());

  function track(id: string, running: boolean) {
    setPending((previous) => {
      const next = new Set(previous);
      if (running) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }

  async function run(
    task: TaskResponse,
    change: TaskChangeKind,
    success: string,
    call: () => Promise<unknown>,
  ): Promise<boolean> {
    setNotice(undefined);
    track(task.id, true);
    try {
      await call();
      toast.success(success, { description: task.title });
      return true;
    } catch (error) {
      if (isStaleTaskError(error)) {
        setNotice({ kind: "stale", change, title: task.title });
      } else if (
        isApiError(error) &&
        (error.status === 409 || error.status === 403)
      ) {
        setNotice({
          kind: "refused",
          change,
          title: task.title,
          detail: error.detail ?? error.title,
        });
      } else {
        setNotice({ kind: "problem", problem: toProblemDetails(error) });
      }
      return false;
    } finally {
      track(task.id, false);
    }
  }

  return {
    notice,
    pending,
    dismissNotice: () => {
      setNotice(undefined);
    },
    /** Takes a lifecycle action on the task, over the `etag` it was read with. */
    act: (task: TaskResponse, action: TaskAction, etag = task.etag) =>
      run(task, action, taskActionDone[action], () =>
        transition.mutateAsync({ id: task.id, etag, action }),
      ),
    /** Assigns the task to `assigneeId` (a subject). */
    assign: (task: TaskResponse, assigneeId: string, etag = task.etag) =>
      run(task, "assign", "Task assigned", () =>
        assign.mutateAsync({ id: task.id, etag, assigneeId }),
      ),
  };
}

export type TaskActions = ReturnType<typeof useTaskActions>;
