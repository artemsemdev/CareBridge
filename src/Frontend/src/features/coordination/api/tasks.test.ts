import { describe, expect, it } from "vitest";
import {
  invalidateNewTask,
  invalidateTasks,
  taskKeys,
} from "@/features/coordination/api/tasks";
import { createTestQueryClient } from "@/test";

function seeded() {
  const queryClient = createTestQueryClient();
  const keys = [
    taskKeys.summary("me"),
    taskKeys.summary("synthetic-persona-omar"),
    taskKeys.list({ assignee: "me" }),
    taskKeys.forCase("case-1"),
  ];
  for (const key of keys) {
    queryClient.setQueryData(key, {});
  }
  const invalidated = () =>
    keys.filter((key) => queryClient.getQueryState(key)?.isInvalidated);
  return { queryClient, keys, invalidated };
}

describe("invalidating tasks", () => {
  it("marks every task query stale, the counters included", async () => {
    const { queryClient, keys, invalidated } = seeded();

    await invalidateTasks(queryClient);

    expect(invalidated()).toEqual(keys);
  });

  it("for a new task, leaves the user's own counters alone: the API creates tasks unassigned", async () => {
    const { queryClient, invalidated } = seeded();

    await invalidateNewTask(queryClient);

    expect(invalidated()).toEqual([
      taskKeys.summary("synthetic-persona-omar"),
      taskKeys.list({ assignee: "me" }),
      taskKeys.forCase("case-1"),
    ]);
  });
});
