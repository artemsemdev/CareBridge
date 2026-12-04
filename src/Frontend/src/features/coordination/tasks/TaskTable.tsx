import { useTable } from "@tanstack/react-table";
import { cn } from "cn";
import {
  taskColumns,
  taskTableFeatures,
} from "@/features/coordination/tasks/task-columns";
import { TaskRowContext } from "@/features/coordination/tasks/task-row-context";
import type { TaskCardProps } from "@/features/coordination/tasks/TaskCard";
import type { TaskResponse } from "@/shared/api/generated/coordination";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

export interface TaskTableProps extends Omit<TaskCardProps, "task"> {
  /** The tasks, in the API's order: earliest due first, then most urgent. */
  tasks: readonly TaskResponse[];
  /** The rows are being replaced (new filters): the table is marked busy. */
  busy?: boolean;
}

/**
 * The queue as a table (TanStack Table), in the API's order: priority, the title (a link to the drawer) and type, the
 * status, the SLA, the assignee, the case and the actions. Every control is in the Tab order; an overdue row is marked
 * by its due cell's words and icon, not by colour alone.
 */
export function TaskTable({ tasks, busy, ...context }: TaskTableProps) {
  const table = useTable({
    features: taskTableFeatures,
    columns: taskColumns,
    data: [...tasks],
    getRowId: (row) => row.id,
  });

  return (
    <TaskRowContext value={context}>
      <Table aria-busy={busy === true || undefined}>
        <TableCaption className="sr-only">
          Tasks, earliest due first, then most urgent.
        </TableCaption>
        <TableHeader>
          {table.getHeaderGroups().map((group) => (
            <TableRow key={group.id}>
              {group.headers.map((header) => (
                <TableHead key={header.id} scope="col">
                  {header.column.id === "actions" ? (
                    <span className="sr-only">Actions</span>
                  ) : (
                    <table.FlexRender header={header} />
                  )}
                </TableHead>
              ))}
            </TableRow>
          ))}
        </TableHeader>
        <TableBody>
          {table.getRowModel().rows.map((row) => (
            <TableRow
              key={row.id}
              data-task-id={row.original.id}
              className={cn(
                (row.original.status === "completed" ||
                  row.original.status === "canceled") &&
                  "text-muted-foreground",
              )}
            >
              {row.getAllCells().map((cell) => (
                <TableCell key={cell.id} className="align-top">
                  <table.FlexRender cell={cell} />
                </TableCell>
              ))}
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TaskRowContext>
  );
}
