import { dueSoonWindowMs } from "@/features/coordination/api/tasks";
import { formatSpan } from "@/features/coordination/components/format";
import type { TaskResponse } from "@/shared/api/generated/coordination";

/**
 * Where a task stands against its due date (its SLA) at `now`:
 *
 * - `overdue`: not closed and past `dueAt` (the API's `overdue`, or the clock has passed it since it was read);
 * - `dueSoon`: not closed and due within the API's "due soon" window (4 hours), as `tasks:summarize` counts it;
 * - `due`: not closed and due later;
 * - `closed`: completed or canceled, when the due date no longer matters.
 */
export type DueState =
  | { kind: "overdue" | "dueSoon" | "due"; text: string }
  | { kind: "closed"; text: string };

export function taskDueState(
  task: Pick<TaskResponse, "dueAt" | "overdue" | "status">,
  now: number,
): DueState {
  const dueAt = Date.parse(task.dueAt);
  if (task.status === "completed" || task.status === "canceled") {
    return { kind: "closed", text: "Closed" };
  }
  const left = dueAt - now;
  if (task.overdue || left <= 0) {
    return { kind: "overdue", text: `Overdue by ${formatSpan(left)}` };
  }
  return {
    kind: left <= dueSoonWindowMs ? "dueSoon" : "due",
    text: `Due in ${formatSpan(left)}`,
  };
}
