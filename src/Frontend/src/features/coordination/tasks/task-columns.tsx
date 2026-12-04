import { createColumnHelper, tableFeatures } from "@tanstack/react-table";
import {
  TaskPriorityBadge,
  TaskStatusBadge,
} from "@/features/coordination/components/TaskBadges";
import {
  TaskActionsCell,
  TaskAssigneeCell,
  TaskCaseCell,
  TaskDueCell,
  TaskTitleCell,
} from "@/features/coordination/tasks/TaskCells";
import type { TaskResponse } from "@/shared/api/generated/coordination";

// TanStack Table 9 without optional features: the API filters, sorts and pages the queue, so the table lays out the
// rows it is given. The columns live at module scope, as the library requires; the cells read what else they need
// from TaskRowContext.
export const taskTableFeatures = tableFeatures({});
const column = createColumnHelper<typeof taskTableFeatures, TaskResponse>();

export const taskColumns = column.columns([
  column.accessor("priority", {
    header: "Priority",
    cell: ({ getValue }) => <TaskPriorityBadge priority={getValue()} />,
  }),
  column.accessor("title", {
    header: "Task",
    cell: ({ row }) => <TaskTitleCell task={row.original} />,
  }),
  column.accessor("status", {
    header: "Status",
    cell: ({ getValue }) => <TaskStatusBadge status={getValue()} />,
  }),
  column.accessor("dueAt", {
    header: "Due",
    cell: ({ row }) => <TaskDueCell task={row.original} />,
  }),
  column.accessor("assigneeId", {
    header: "Assignee",
    cell: ({ row }) => <TaskAssigneeCell task={row.original} />,
  }),
  column.display({
    id: "case",
    header: "Case",
    cell: ({ row }) => <TaskCaseCell task={row.original} />,
  }),
  column.display({
    id: "actions",
    header: "Actions",
    cell: ({ row }) => <TaskActionsCell task={row.original} />,
  }),
]);
