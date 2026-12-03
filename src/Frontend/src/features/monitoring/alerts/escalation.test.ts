import { describe, expect, it } from "vitest";
import {
  escalationState,
  escalationText,
  formatRemaining,
} from "@/features/monitoring/alerts/escalation";

const due = "2026-12-03T10:15:00.000Z";
const dueMs = Date.parse(due);
const minute = 60_000;

describe("escalationState", () => {
  it("counts down an Open Critical alert to its due time", () => {
    expect(
      escalationState(
        { status: "open", escalatedAt: null, escalationDueAt: due },
        dueMs - 5 * minute,
      ),
    ).toEqual({ kind: "counting", remainingMs: 5 * minute });
  });

  it("is due once the time has passed, until the API records the escalation", () => {
    const alert = {
      status: "open",
      escalatedAt: null,
      escalationDueAt: due,
    } as const;
    expect(escalationState(alert, dueMs)).toEqual({ kind: "due" });
    expect(escalationState(alert, dueMs + minute)).toEqual({ kind: "due" });
  });

  it("is escalated when the API recorded it", () => {
    expect(
      escalationState(
        { status: "open", escalatedAt: due, escalationDueAt: null },
        dueMs,
      ),
    ).toEqual({ kind: "escalated", at: due });
  });

  it.each([
    [
      "acknowledged",
      { status: "acknowledged", escalatedAt: due, escalationDueAt: null },
    ],
    [
      "resolved",
      { status: "resolved", escalatedAt: null, escalationDueAt: null },
    ],
    [
      "not critical",
      { status: "open", escalatedAt: null, escalationDueAt: null },
    ],
  ] as const)("is none for an alert that is %s", (_, alert) => {
    expect(escalationState(alert, dueMs)).toEqual({ kind: "none" });
  });
});

describe("formatRemaining", () => {
  it.each([
    [15 * minute, "Escalates in 15 min"],
    [14 * minute + 1, "Escalates in 15 min"],
    [minute, "Escalates in 1 min"],
    [59_000, "Escalates in 59 s"],
    [400, "Escalates in 1 s"],
    [125 * minute, "Escalates in 2 h 5 min"],
  ])("writes %i ms as %s", (remaining, text) => {
    expect(formatRemaining(remaining)).toBe(text);
  });
});

describe("escalationText", () => {
  it("names each state", () => {
    expect(escalationText({ kind: "none" })).toBeUndefined();
    expect(escalationText({ kind: "counting", remainingMs: 2 * minute })).toBe(
      "Escalates in 2 min",
    );
    expect(escalationText({ kind: "due" })).toBe("Escalation due");
    expect(escalationText({ kind: "escalated", at: due })).toBe("Escalated");
  });
});
