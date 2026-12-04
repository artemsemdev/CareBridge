// The Coordination feature's public surface (src/features/README.md): what the route options, the shell and the live
// updates hook (#81) need. The pages and the case tabs are imported from their own modules, so that they stay in their
// route's chunk.
export {
  caseTasksQueryOptions,
  invalidateNewTask,
  invalidateTasks,
  taskKeys,
  taskQueryOptions,
  taskQueueQueryOptions,
  taskSummaryQueryOptions,
} from "@/features/coordination/api/tasks";
export type {
  TaskListParams,
  TaskQueueQuery,
} from "@/features/coordination/api/tasks";
export {
  appointmentKeys,
  caseAppointmentsQueryOptions,
} from "@/features/coordination/api/appointments";
export { taskQueueSearchSchema } from "@/features/coordination/tasks/task-queue-search";
export type { TaskQueueSearch } from "@/features/coordination/tasks/task-queue-search";
export { taskNavCount } from "@/features/coordination/components/task-nav-count";
