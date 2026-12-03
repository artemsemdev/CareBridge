import { describe, expect, it } from "vitest";
import { todayIsoDate } from "@/features/care-management/components/format";
import {
  byDueDate,
  countMilestones,
  milestoneState,
  nextOpenMilestone,
} from "@/features/care-management/components/milestones";
import {
  buildMilestone,
  fixtureToday,
  mixedCarePlan,
} from "@/features/care-management/testing/case-fixtures";

describe("milestoneState", () => {
  it.each([
    ["pending", "2026-12-25", "upcoming"],
    // The scheduler has not marked it due yet: still upcoming until it does.
    ["pending", "2026-12-01", "upcoming"],
    ["due", fixtureToday, "due"],
    ["due", "2026-12-02", "overdue"],
    ["completed", "2026-12-01", "completed"],
    ["skipped", "2026-12-01", "skipped"],
    ["missed", "2026-11-20", "missed"],
  ] as const)("a %s milestone due %s is %s", (status, dueDate, expected) => {
    expect(milestoneState({ status, dueDate }, fixtureToday)).toBe(expected);
  });
});

describe("byDueDate", () => {
  it("orders by due date and keeps the template's order within a day", () => {
    const later = buildMilestone(1, { dueDate: "2026-12-10" });
    const first = buildMilestone(2, { dueDate: "2026-12-01" });
    const sameDay = buildMilestone(3, { dueDate: "2026-12-10" });

    expect(byDueDate([later, first, sameDay])).toEqual([first, later, sameDay]);
  });
});

describe("nextOpenMilestone", () => {
  it("is the open milestone that falls due first", () => {
    expect(nextOpenMilestone(mixedCarePlan.milestones)?.code).toBe(
      "cardiology-follow-up",
    );
  });

  it("is undefined when every milestone is resolved", () => {
    expect(
      nextOpenMilestone([buildMilestone(1, { status: "completed" })]),
    ).toBeUndefined();
  });
});

describe("countMilestones", () => {
  it("counts each status and the resolved ones", () => {
    expect(countMilestones(mixedCarePlan.milestones)).toEqual({
      total: 6,
      resolved: 3,
      completed: 1,
      skipped: 1,
      missed: 1,
      due: 2,
      pending: 1,
    });
  });
});

describe("todayIsoDate", () => {
  it("is the UTC calendar date", () => {
    expect(todayIsoDate(new Date("2026-12-03T23:30:00-05:00"))).toBe(
      "2026-12-04",
    );
  });
});
