import type { TaskAction } from "@/features/coordination/api/tasks";
import type {
  CareTaskStatus,
  TaskResponse,
} from "@/shared/api/generated/coordination";

/**
 * The task state machine as the coordination README states it ("Lifecycle"): the statuses each action starts from.
 * `task-actions.test.ts` checks it against the README's diagram. Completed and canceled tasks are closed.
 */
export const taskTransitions: Record<TaskAction, readonly CareTaskStatus[]> = {
  start: ["open"],
  complete: ["inProgress"],
  defer: ["open", "inProgress"],
  reopen: ["inProgress", "deferred"],
  cancel: ["open", "inProgress", "deferred"],
};

/** The status an action leads to. */
export const taskActionTargets: Record<TaskAction, CareTaskStatus> = {
  start: "inProgress",
  complete: "completed",
  defer: "deferred",
  reopen: "open",
  cancel: "canceled",
};

/** The actions in the order the screens offer them: the one that moves the work on first. */
export const taskActionOrder: readonly TaskAction[] = [
  "start",
  "complete",
  "reopen",
  "defer",
  "cancel",
];

/** The actions a card or a row offers: the ones that move the work on. Defer and cancel are in the drawer. */
export const cardActions: readonly TaskAction[] = [
  "start",
  "complete",
  "reopen",
];

export const taskActionLabels: Record<TaskAction, string> = {
  start: "Start",
  complete: "Complete",
  defer: "Defer",
  reopen: "Reopen",
  cancel: "Cancel task",
};

/** What a successful action says (a toast). */
export const taskActionDone: Record<TaskAction, string> = {
  start: "Task started",
  complete: "Task completed",
  defer: "Task deferred",
  reopen: "Task reopened",
  cancel: "Task canceled",
};

/** What the user may do, from the session (ADR-018 §4). */
export interface TaskAbilities {
  /** `coordination.write`: the lifecycle actions. */
  canWrite: boolean;
  /** `coordination.assign`: assign and reassign. */
  canAssign: boolean;
  /** The user's subject, to compare with the task's `assigneeId`. */
  subject: string;
}

export function isClosedTask(task: Pick<TaskResponse, "status">): boolean {
  return task.status === "completed" || task.status === "canceled";
}

/**
 * The lifecycle actions the user may take on the task now: the status allows them (`taskTransitions`), the user holds
 * `coordination.write`, and the assignment rules let them (`blockedTaskAction`).
 */
export function availableTaskActions(
  task: Pick<TaskResponse, "status" | "assigneeId">,
  abilities: TaskAbilities,
): TaskAction[] {
  if (!abilities.canWrite) {
    return [];
  }
  return taskActionOrder.filter(
    (action) =>
      taskTransitions[action].includes(task.status) &&
      blockedTaskAction(task, action, abilities.subject) === undefined,
  );
}

/**
 * Why an action the status allows is refused to this user by the assignment rules (README, "Assignment rules"), or
 * `undefined`: nobody starts a task assigned to someone else (`task.assigned-to-another`), and only the assignee
 * completes a task (`task.only-assignee-completes`).
 */
export function blockedTaskAction(
  task: Pick<TaskResponse, "status" | "assigneeId">,
  action: TaskAction,
  subject: string,
): string | undefined {
  if (!taskTransitions[action].includes(task.status)) {
    return undefined;
  }
  if (
    action === "start" &&
    task.assigneeId !== null &&
    task.assigneeId !== subject
  ) {
    return "It is assigned to someone else: reassign it before starting it.";
  }
  if (action === "complete" && task.assigneeId !== subject) {
    return "Only its assignee can complete it.";
  }
  return undefined;
}

/** True when the user may take the task: `coordination.assign`, an open task, and not theirs already. */
export function canAssignToMe(
  task: Pick<TaskResponse, "status" | "assigneeId">,
  abilities: TaskAbilities,
): boolean {
  return (
    abilities.canAssign &&
    !isClosedTask(task) &&
    task.assigneeId !== abilities.subject
  );
}

/** How a task's assignee reads: "You", the subject the API returns (there is no user directory), or "Unassigned". */
export function assigneeLabel(
  assigneeId: string | null,
  subject: string,
): string {
  if (assigneeId === null) {
    return "Unassigned";
  }
  return assigneeId === subject ? "You" : assigneeId;
}
