import { expect } from "@playwright/test";
import type { Seed } from "./seed.ts";

/** A care task as the Coordination API lists it, with the fields the tests read. */
export interface SeededTask {
  id: string;
  caseId: string;
  title: string;
  status: string;
  assigneeId: string | null;
}

/**
 * Waits until the case has `count` tasks, as the alert-to-task policy creates them after an alert (asynchronously),
 * and returns them. It asks the API every 2 seconds rather than reloading a page: every persona's requests share one
 * rate limit at the BFF (300 a minute), and the tests run in parallel.
 */
export async function waitForTasks(
  seed: Seed,
  caseId: string,
  count: number,
): Promise<SeededTask[]> {
  let tasks: SeededTask[] = [];
  await expect
    .poll(
      async () => {
        const response = await seed.api.get(
          `/api/coordination/v1/tasks?caseId=${caseId}`,
        );
        expect(response.status(), await response.text()).toBe(200);
        tasks = ((await response.json()) as { items: SeededTask[] }).items;
        return tasks.length;
      },
      { timeout: 60_000, intervals: [2_000] },
    )
    .toBe(count);
  return tasks;
}
