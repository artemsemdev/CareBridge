import { QueryClient } from "@tanstack/react-query";
import { describe, expect, it } from "vitest";
import { createQueryKeys } from "@/shared/api/query-keys";

interface CaseFilters {
  status?: string;
  assignee?: string;
}

const caseKeys = createQueryKeys<CaseFilters>("care-management", "cases");

describe("createQueryKeys", () => {
  it("builds the key hierarchy from the context and the resource", () => {
    expect(caseKeys.all).toEqual(["care-management", "cases"]);
    expect(caseKeys.lists()).toEqual(["care-management", "cases", "list"]);
    expect(caseKeys.list({ status: "Open" })).toEqual([
      "care-management",
      "cases",
      "list",
      { status: "Open" },
    ]);
    expect(caseKeys.details()).toEqual(["care-management", "cases", "detail"]);
    expect(caseKeys.detail("42")).toEqual([
      "care-management",
      "cases",
      "detail",
      "42",
    ]);
  });

  it("keeps resources and contexts apart", () => {
    const taskKeys = createQueryKeys("coordination", "tasks");

    expect(taskKeys.detail("42")).not.toEqual(caseKeys.detail("42"));
  });

  it("lets lists() invalidate every list, whatever its filters, and no detail", async () => {
    const queryClient = new QueryClient();
    queryClient.setQueryData(caseKeys.list({ status: "Open" }), []);
    queryClient.setQueryData(caseKeys.list({ assignee: "cora" }), []);
    queryClient.setQueryData(caseKeys.detail("42"), { id: "42" });

    await queryClient.invalidateQueries({ queryKey: caseKeys.lists() });

    const isInvalidated = (key: readonly unknown[]) =>
      queryClient.getQueryState(key)?.isInvalidated;
    expect(isInvalidated(caseKeys.list({ status: "Open" }))).toBe(true);
    expect(isInvalidated(caseKeys.list({ assignee: "cora" }))).toBe(true);
    expect(isInvalidated(caseKeys.detail("42"))).toBe(false);
  });

  it("lets all invalidate everything about the resource", async () => {
    const queryClient = new QueryClient();
    queryClient.setQueryData(caseKeys.list({}), []);
    queryClient.setQueryData(caseKeys.detail("42"), { id: "42" });

    await queryClient.invalidateQueries({ queryKey: caseKeys.all });

    expect(queryClient.getQueryState(caseKeys.list({}))?.isInvalidated).toBe(
      true,
    );
    expect(
      queryClient.getQueryState(caseKeys.detail("42"))?.isInvalidated,
    ).toBe(true);
  });
});
