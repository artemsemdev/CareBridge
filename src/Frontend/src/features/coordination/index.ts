// The Coordination feature's public surface (src/features/README.md): the care tasks' query keys and the invalidation
// the live updates hook (#81) uses. The work queue and the task screens come with #82.
export { invalidateTasks, taskKeys } from "@/features/coordination/api/tasks";
export type { TaskListParams } from "@/features/coordination/api/tasks";
