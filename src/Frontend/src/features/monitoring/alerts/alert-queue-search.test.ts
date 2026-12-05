import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import {
  alertQueueSearchSchema,
  alertSeverities,
  alertStatuses,
  alertTypes,
  formatStatuses,
  hasAlertFilters,
  noAlertFilters,
  toAlertListParams,
} from "@/features/monitoring/alerts/alert-queue-search";
import { batchOutcomeLabels } from "@/features/monitoring/alerts/batch-outcome";
import { repoPath } from "@/test/repo-path";

const caseGuid = "019ae1a0-0000-7000-8000-000000000001";

function parse(search: Record<string, unknown>) {
  return alertQueueSearchSchema.parse(search);
}

describe("the alert queue's search params", () => {
  it("is the default view without params: open and acknowledged alerts, every severity and type", () => {
    const search = parse({});
    expect(search).toEqual(noAlertFilters);
    expect(hasAlertFilters(search)).toBe(false);
    expect(toAlertListParams(search)).toEqual({
      status: ["open", "acknowledged"],
    });
  });

  it("normalizes the lists to the filters' order, each value once", () => {
    expect(
      parse({
        status: "resolved,open,open",
        severity: "low,critical",
        type: "trend,threshold",
      }),
    ).toEqual({
      ...noAlertFilters,
      status: "open,resolved",
      severity: "critical,low",
      type: "threshold,trend",
    });
  });

  it("drops unknown values, and a list with none left", () => {
    expect(parse({ severity: "urgent,high", type: "bogus" })).toEqual({
      ...noAlertFilters,
      severity: "high",
    });
  });

  it("leaves the status out when it is the default view", () => {
    expect(parse({ status: "acknowledged,open" }).status).toBeUndefined();
    expect(formatStatuses(["open", "acknowledged"])).toBeUndefined();
    expect(formatStatuses(["open"])).toBe("open");
    expect(formatStatuses(["open", "acknowledged", "resolved"])).toBe(
      "open,acknowledged,resolved",
    );
  });

  it("accepts escalated as a boolean only", () => {
    expect(parse({ escalated: true }).escalated).toBe(true);
    expect(parse({ escalated: false }).escalated).toBe(false);
    expect(parse({ escalated: "yes" }).escalated).toBeUndefined();
  });

  it("accepts a case id that is a GUID, lower-cased", () => {
    expect(parse({ caseId: caseGuid.toUpperCase() }).caseId).toBe(caseGuid);
    expect(parse({ caseId: "PT-900001" }).caseId).toBeUndefined();
  });

  it("turns every filter into the API's query", () => {
    const search = parse({
      status: "resolved",
      severity: "critical,high",
      type: "threshold",
      escalated: true,
      caseId: caseGuid,
    });
    expect(hasAlertFilters(search)).toBe(true);
    expect(toAlertListParams(search)).toEqual({
      status: ["resolved"],
      severity: ["critical", "high"],
      type: ["threshold"],
      escalated: true,
      caseId: caseGuid,
    });
  });
});

// The snapshot openapi.config.ts generates the client from (paths relative to src/Frontend, where Vitest runs).
const document = JSON.parse(
  readFileSync(repoPath("contracts/openapi/monitoring.v1.json"), "utf8"),
) as { components: { schemas: Record<string, { enum?: string[] }> } };

function apiEnum(name: string): string[] {
  return [...(document.components.schemas[name]?.enum ?? [])].sort();
}

describe("the queue's filters and the OpenAPI document", () => {
  it.each([
    ["AlertStatus", alertStatuses],
    ["Severity", alertSeverities],
    ["AlertType", alertTypes],
    ["BatchAcknowledgeOutcome", Object.keys(batchOutcomeLabels)],
  ])("offer every value of %s", (name, values) => {
    expect([...values].sort()).toEqual(apiEnum(name));
  });
});
