import type { TaskResponse } from "@/shared/api/generated/coordination";

/** One step of a task's history, as its timestamps record it. */
export interface TaskHistoryEntry {
  key: string;
  at: string;
  text: string;
}

/**
 * The task's history from what the API keeps: the time of each step (`openedAt`, `assignedAt`, `startedAt`,
 * `deferredAt`, `completedAt`, `canceledAt`) and who completed or canceled it, oldest first. The API keeps the latest
 * time of each step only (a task started twice shows its second start); the audit context (M6) holds the full trail.
 */
export function taskHistory(
  task: TaskResponse,
  subject: string,
): TaskHistoryEntry[] {
  const who = (id: string | null) =>
    id === null ? "" : ` by ${id === subject ? "you" : id}`;
  const entries: (TaskHistoryEntry | undefined)[] = [
    { key: "opened", at: task.openedAt, text: "Created" },
    task.assignedAt === null
      ? undefined
      : {
          key: "assigned",
          at: task.assignedAt,
          text: `Assigned to ${task.assigneeId === subject ? "you" : (task.assigneeId ?? "nobody")}`,
        },
    task.startedAt === null
      ? undefined
      : { key: "started", at: task.startedAt, text: "Started" },
    task.deferredAt === null
      ? undefined
      : { key: "deferred", at: task.deferredAt, text: "Deferred" },
    task.completedAt === null
      ? undefined
      : {
          key: "completed",
          at: task.completedAt,
          text: `Completed${who(task.completedBy)}`,
        },
    task.canceledAt === null
      ? undefined
      : {
          key: "canceled",
          at: task.canceledAt,
          text: `Canceled${who(task.canceledBy)}`,
        },
  ];
  return entries
    .filter((entry): entry is TaskHistoryEntry => entry !== undefined)
    .sort((a, b) => Date.parse(a.at) - Date.parse(b.at));
}
