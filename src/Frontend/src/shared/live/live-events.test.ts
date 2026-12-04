import { describe, expect, it } from "vitest";
import {
  parseAlertChanged,
  parseNotificationReceived,
  parseTaskChanged,
} from "@/shared/live/live-events";

// The BFF's push payloads (src/Bff/CareBridge.Bff/README.md, "Live updates"): checked at run time, a payload that does
// not match is ignored.

describe("alertChanged", () => {
  it("accepts the contract, with or without the reading", () => {
    const raised = {
      change: "raised",
      alertId: "a-1",
      caseId: "c-1",
      severity: "critical",
      observationId: "o-1",
    };
    expect(parseAlertChanged(raised)).toEqual(raised);
    expect(
      parseAlertChanged({
        change: "resolved",
        alertId: "a-1",
        caseId: "c-1",
        severity: "low",
      }),
    ).toEqual({
      change: "resolved",
      alertId: "a-1",
      caseId: "c-1",
      severity: "low",
    });
  });

  it.each([
    ["an unknown change", { change: "deleted" }],
    ["an unknown severity", { severity: "Critical" }],
    ["an empty alert id", { alertId: "" }],
    ["no case", { caseId: undefined }],
  ])("ignores %s", (_name, override) => {
    expect(
      parseAlertChanged({
        change: "raised",
        alertId: "a-1",
        caseId: "c-1",
        severity: "high",
        ...override,
      }),
    ).toBeUndefined();
  });

  it.each([null, "raised", 42, []])("ignores %j", (payload) => {
    expect(parseAlertChanged(payload)).toBeUndefined();
  });
});

describe("notificationReceived", () => {
  it("accepts a notification about an alert, and one without", () => {
    expect(
      parseNotificationReceived({
        notificationId: "n-1",
        alertId: "a-1",
        caseId: "c-1",
      }),
    ).toEqual({ notificationId: "n-1", alertId: "a-1", caseId: "c-1" });
    expect(parseNotificationReceived({ notificationId: "n-1" })).toEqual({
      notificationId: "n-1",
    });
  });

  it("ignores one without an id", () => {
    expect(parseNotificationReceived({ alertId: "a-1" })).toBeUndefined();
  });
});

describe("taskChanged", () => {
  it("accepts each change", () => {
    expect(
      parseTaskChanged({
        change: "assigned",
        taskId: "t-1",
        caseId: "c-1",
        priority: "urgent",
        assignedToYou: true,
      }),
    ).toEqual({
      change: "assigned",
      taskId: "t-1",
      caseId: "c-1",
      priority: "urgent",
      assignedToYou: true,
    });
    expect(
      parseTaskChanged({
        change: "statusChanged",
        taskId: "t-1",
        caseId: "c-1",
        status: "inProgress",
      }),
    ).toBeDefined();
  });

  it("ignores an unknown status", () => {
    expect(
      parseTaskChanged({
        change: "statusChanged",
        taskId: "t-1",
        caseId: "c-1",
        status: "InProgress",
      }),
    ).toBeUndefined();
  });
});
