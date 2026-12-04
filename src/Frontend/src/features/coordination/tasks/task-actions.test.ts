import { describe, expect, it } from "vitest";
import type { TaskAction } from "@/features/coordination/api/tasks";
import { taskNavCount } from "@/features/coordination/components/task-nav-count";
import { assignTaskSchema } from "@/features/coordination/tasks/assign-task-schema";
import {
  assigneeLabel,
  availableTaskActions,
  blockedTaskAction,
  canAssignToMe,
  taskActionTargets,
  taskTransitions,
} from "@/features/coordination/tasks/task-actions";
import type { TaskAbilities } from "@/features/coordination/tasks/task-actions";
import { taskHistory } from "@/features/coordination/tasks/task-history";
import {
  buildTask,
  coraSubject,
  omarSubject,
} from "@/features/coordination/testing/task-fixtures";
import type { CareTaskStatus } from "@/shared/api/generated/coordination";

// The task rules the screens apply, held to the coordination README ("Task lifecycle", "Assignment rules").

const cora: TaskAbilities = {
  canWrite: true,
  canAssign: true,
  subject: coraSubject,
};
const omar: TaskAbilities = {
  canWrite: false,
  canAssign: true,
  subject: omarSubject,
};
const drLee: TaskAbilities = {
  canWrite: false,
  canAssign: false,
  subject: "synthetic-persona-dr-lee",
};

describe("the task state machine", () => {
  // README: open -start-> inProgress -complete-> completed; defer from open or inProgress; reopen from inProgress or
  // deferred (back to open); cancel from open, inProgress or deferred.
  it.each<[TaskAction, CareTaskStatus[], CareTaskStatus]>([
    ["start", ["open"], "inProgress"],
    ["complete", ["inProgress"], "completed"],
    ["defer", ["open", "inProgress"], "deferred"],
    ["reopen", ["inProgress", "deferred"], "open"],
    ["cancel", ["open", "inProgress", "deferred"], "canceled"],
  ])("%s leaves %j for %s", (action, from, to) => {
    expect([...taskTransitions[action]].sort()).toEqual([...from].sort());
    expect(taskActionTargets[action]).toBe(to);
  });
});

describe("availableTaskActions", () => {
  it("offers what the status and the assignment rules allow", () => {
    expect(
      availableTaskActions({ status: "open", assigneeId: null }, cora),
    ).toEqual(["start", "defer", "cancel"]);
    expect(
      availableTaskActions(
        { status: "inProgress", assigneeId: coraSubject },
        cora,
      ),
    ).toEqual(["complete", "reopen", "defer", "cancel"]);
    expect(
      availableTaskActions(
        { status: "inProgress", assigneeId: omarSubject },
        cora,
      ),
    ).toEqual(["reopen", "defer", "cancel"]);
    expect(
      availableTaskActions({ status: "completed", assigneeId: null }, cora),
    ).toEqual([]);
  });

  it("offers nothing without coordination.write", () => {
    const task = { status: "open", assigneeId: null } as const;
    expect(availableTaskActions(task, omar)).toEqual([]);
    expect(availableTaskActions(task, drLee)).toEqual([]);
  });
});

describe("blockedTaskAction", () => {
  it("explains the assignment rules", () => {
    expect(
      blockedTaskAction(
        { status: "open", assigneeId: omarSubject },
        "start",
        coraSubject,
      ),
    ).toBe("It is assigned to someone else: reassign it before starting it.");
    expect(
      blockedTaskAction(
        { status: "inProgress", assigneeId: null },
        "complete",
        coraSubject,
      ),
    ).toBe("Only its assignee can complete it.");
    // A status that does not allow the action needs no explanation.
    expect(
      blockedTaskAction(
        { status: "completed", assigneeId: omarSubject },
        "start",
        coraSubject,
      ),
    ).toBeUndefined();
  });
});

describe("assignment", () => {
  it("lets coordination.assign take a task that is not theirs and still active", () => {
    expect(canAssignToMe({ status: "open", assigneeId: null }, omar)).toBe(
      true,
    );
    expect(
      canAssignToMe({ status: "open", assigneeId: omarSubject }, omar),
    ).toBe(false);
    expect(canAssignToMe({ status: "canceled", assigneeId: null }, omar)).toBe(
      false,
    );
    expect(canAssignToMe({ status: "open", assigneeId: null }, drLee)).toBe(
      false,
    );
  });

  it("names the assignee without a directory", () => {
    expect(assigneeLabel(null, coraSubject)).toBe("Unassigned");
    expect(assigneeLabel(coraSubject, coraSubject)).toBe("You");
    expect(assigneeLabel(omarSubject, coraSubject)).toBe(omarSubject);
  });

  it.each([
    ["", "Enter the user ID of the person who gets the task."],
    ["two words", "A user ID has no spaces."],
    ["x".repeat(257), "A user ID is at most 256 characters."],
  ])("refuses the user ID %j", (assigneeId, message) => {
    const result = assignTaskSchema.safeParse({ assigneeId });
    expect(result.success).toBe(false);
    expect(result.error?.issues[0]?.message).toBe(message);
  });

  it("trims the user ID", () => {
    expect(assignTaskSchema.parse({ assigneeId: ` ${omarSubject} ` })).toEqual({
      assigneeId: omarSubject,
    });
  });
});

describe("taskHistory", () => {
  it("lists the recorded steps oldest first, naming the user as you", () => {
    const task = buildTask(1, {
      status: "completed",
      assigneeId: coraSubject,
      assignedAt: "2026-12-03T09:40:00.000Z",
      startedAt: "2026-12-03T09:45:00.000Z",
      completedAt: "2026-12-03T09:55:00.000Z",
      completedBy: coraSubject,
    });
    expect(taskHistory(task, coraSubject).map((entry) => entry.text)).toEqual([
      "Created",
      "Assigned to you",
      "Started",
      "Completed by you",
    ]);
    expect(taskHistory(task, omarSubject).at(-1)?.text).toBe(
      `Completed by ${coraSubject}`,
    );
  });
});

describe("taskNavCount", () => {
  it("counts the active tasks, the overdue ones as urgent", () => {
    expect(
      taskNavCount({
        open: 2,
        inProgress: 1,
        deferred: 1,
        overdue: 1,
        dueSoon: 2,
        unassigned: 0,
      }),
    ).toEqual({
      count: 4,
      urgent: 1,
      description: "4 active, 1 overdue, 2 due soon",
    });
    expect(
      taskNavCount({
        open: "0",
        inProgress: "0",
        deferred: "0",
        overdue: "0",
        dueSoon: "0",
        unassigned: "3",
      }),
    ).toEqual({ count: 0, urgent: 0, description: "0 active" });
  });
});
