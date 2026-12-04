import type { QueryClient } from "@tanstack/react-query";
import { createQueryKeys } from "@/shared/api";
import type { operations } from "@/shared/api/generated/coordination";

/** The filters of a task list as the API takes them (`GET /v1/tasks`, without the paging), and as its query key holds them (#82). */
export type TaskListParams = Omit<
  NonNullable<operations["ListTasks"]["parameters"]["query"]>,
  "cursor" | "pageSize"
>;

/**
 * The query keys of the care tasks: `["coordination", "tasks", ...]`. The work queue's lists are `list(params)`, one
 * task `detail(id)` (#82). Every change of a task invalidates `all`.
 */
export const taskKeys = createQueryKeys<TaskListParams>(
  "coordination",
  "tasks",
);

/**
 * Marks every task query stale and refetches the ones on screen. For other features and the live updates hook (#81),
 * which must not reach into `taskKeys`.
 */
export function invalidateTasks(queryClient: QueryClient): Promise<void> {
  return queryClient.invalidateQueries({ queryKey: taskKeys.all });
}
