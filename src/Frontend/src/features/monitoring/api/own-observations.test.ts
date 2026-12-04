import { describe, expect, it, vi } from "vitest";
import {
  invalidateAlerts,
  isOwnObservation,
  markOwnObservation,
  recordObservationMutationOptions,
} from "@/features/monitoring";
import { ownObservationLimit } from "@/features/monitoring/api/own-observations";
import { invalidateTasks } from "@/features/coordination";
import { createTestQueryClient } from "@/test";

describe("the readings this tab recorded", () => {
  it("remembers a recorded reading", async () => {
    const queryClient = createTestQueryClient();
    const options = recordObservationMutationOptions(queryClient);

    await options.onSuccess?.(
      // Only the id and the case matter to onSuccess.
      { id: "observation-recorded", caseId: "case-1" } as never,
      { request: {} as never, idempotencyKey: "k" },
      undefined,
      {} as never,
    );

    expect(isOwnObservation("observation-recorded")).toBe(true);
    expect(isOwnObservation("observation-of-a-device")).toBe(false);
  });

  it("forgets the oldest beyond its limit, and keeps one marked again", () => {
    markOwnObservation("first");
    markOwnObservation("second");
    for (let index = 0; index < ownObservationLimit - 2; index += 1) {
      markOwnObservation(`filler-${String(index)}`);
    }
    markOwnObservation("first");

    markOwnObservation("newest");

    expect(isOwnObservation("first")).toBe(true);
    expect(isOwnObservation("second")).toBe(false);
    expect(isOwnObservation("newest")).toBe(true);
  });
});

describe("the invalidation helpers", () => {
  it.each([
    ["alerts", invalidateAlerts, ["monitoring", "alerts"]],
    ["tasks", invalidateTasks, ["coordination", "tasks"]],
  ] as const)("invalidate every %s query", async (_name, helper, key) => {
    const queryClient = createTestQueryClient();
    const invalidate = vi.spyOn(queryClient, "invalidateQueries");

    await helper(queryClient);

    expect(invalidate).toHaveBeenCalledWith({ queryKey: key });
  });
});
