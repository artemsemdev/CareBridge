import { createContext, useContext } from "react";
import type { TaskCardProps } from "@/features/coordination/tasks/TaskCard";

/**
 * What the table's cells need besides their task: the user's abilities, the actions, the running changes and the
 * queue's search params (for the drawer links). The columns live at module scope (TanStack Table's rule), so
 * `TaskTable` provides this to them instead of closing over it.
 */
export type TaskRowContextValue = Omit<TaskCardProps, "task">;

export const TaskRowContext = createContext<TaskRowContextValue | null>(null);

export function useTaskRow(): TaskRowContextValue {
  const value = useContext(TaskRowContext);
  if (value === null) {
    throw new Error("The task table's cells render inside TaskTable.");
  }
  return value;
}
