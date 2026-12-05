import { readdirSync } from "node:fs";
import { describe, expect, it } from "vitest";
import {
  auditEventTypes,
  shortEventType,
} from "@/features/audit/explorer/audit-event-types";
import { repoPath } from "@/test/repo-path";

describe("auditEventTypes", () => {
  it("are the event types of contracts/events, which the audit log records", () => {
    const committed = readdirSync(repoPath("contracts/events"))
      .filter((file) => file.endsWith(".schema.json"))
      .map((file) => file.replace(/\.v\d+\.schema\.json$/, ""));

    expect([...auditEventTypes].sort()).toEqual([...new Set(committed)].sort());
  });
});

describe("shortEventType", () => {
  it("is the event part of the type name", () => {
    expect(shortEventType("carebridge.monitoring.alert-raised")).toBe(
      "alert-raised",
    );
    expect(shortEventType("alert-raised")).toBe("alert-raised");
  });
});
