import type { TaskSummaryResponse } from "@/shared/api/generated/coordination";
import type { NavCount } from "@/shared/layout/navigation";

/**
 * The sidebar's Tasks counter from the user's summary (`GET /v1/tasks:summarize?assignee=me`): the user's active
 * tasks (open, in progress and deferred), the overdue ones shown prominently, and for screen readers "4 active,
 * 1 overdue, 2 due soon".
 */
export function taskNavCount(summary: TaskSummaryResponse): NavCount {
  const active =
    Number(summary.open) +
    Number(summary.inProgress) +
    Number(summary.deferred);
  const overdue = Number(summary.overdue);
  const dueSoon = Number(summary.dueSoon);
  const parts = [`${String(active)} active`];
  if (overdue > 0) {
    parts.push(`${String(overdue)} overdue`);
  }
  if (dueSoon > 0) {
    parts.push(`${String(dueSoon)} due soon`);
  }
  return { count: active, urgent: overdue, description: parts.join(", ") };
}
