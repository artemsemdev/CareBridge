import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { taskQueueSearchSchema } from "@/features/coordination";
import { TaskQueuePage } from "@/features/coordination/tasks/TaskQueuePage";

/**
 * `/tasks?view=&layout=&status=&priority=&type=&caseId=&task=`: the work queue (#82), for `coordination.read`. The
 * search params are the queue's view, layout and filters, and the task open in the drawer, validated by the feature's
 * schema; the order is always the API's (earliest due first, then most urgent).
 */
export const Route = createFileRoute("/tasks")({
  staticData: { breadcrumb: "Tasks" },
  validateSearch: taskQueueSearchSchema,
  beforeLoad: (options) => requireNavAccess("tasks", options),
  component: TaskQueuePage,
});
