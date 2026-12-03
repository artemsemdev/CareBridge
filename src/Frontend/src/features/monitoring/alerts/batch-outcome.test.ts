import { describe, expect, it } from "vitest";
import { summarizeBatch } from "@/features/monitoring/alerts/batch-outcome";
import type { BatchAcknowledgeAlertResult } from "@/shared/api/generated/monitoring";

function result(
  id: string,
  outcome: BatchAcknowledgeAlertResult["outcome"],
  detail: string | null = null,
): BatchAcknowledgeAlertResult {
  return { id, outcome, etag: null, alert: null, detail };
}

const alerts = [
  { id: "a", title: "Alert A" },
  { id: "b", title: "Alert B" },
  { id: "c", title: "Alert C" },
  { id: "d", title: "Alert D" },
];

describe("summarizeBatch", () => {
  it("counts the acknowledged alerts", () => {
    expect(
      summarizeBatch(
        [result("a", "acknowledged"), result("b", "acknowledged")],
        alerts,
      ),
    ).toEqual({ text: "2 acknowledged", acknowledged: 2, misses: [] });
  });

  it("names each alert it did not acknowledge, and says the queue was refreshed", () => {
    const summary = summarizeBatch(
      [
        result("d", "notFound"),
        result("a", "acknowledged"),
        result("b", "preconditionFailed", "It changed."),
        result("c", "conflict"),
        result("e", "acknowledged"),
      ],
      alerts,
    );
    expect(summary.text).toBe(
      "2 acknowledged, 1 changed elsewhere, 1 already handled, 1 no longer exists — refreshed",
    );
    expect(summary.acknowledged).toBe(2);
    expect(summary.misses).toEqual([
      { id: "d", title: "Alert D", outcome: "notFound", detail: null },
      {
        id: "b",
        title: "Alert B",
        outcome: "preconditionFailed",
        detail: "It changed.",
      },
      { id: "c", title: "Alert C", outcome: "conflict", detail: null },
    ]);
  });

  it("names an alert it does not know by its id", () => {
    expect(
      summarizeBatch([result("x", "notFound")], alerts).misses[0]?.title,
    ).toBe("x");
  });
});
