import { describe, expect, it } from "vitest";
import { toTaskListQuery } from "@/features/coordination/api/tasks";
import {
  hasTaskFilters,
  taskPriorities,
  taskQueueSearchSchema,
  taskStatuses,
  taskTypes,
  toTaskQueueQuery,
  toViewParam,
} from "@/features/coordination/tasks/task-queue-search";
import type { components } from "@/shared/api/generated/coordination";

type Schemas = components["schemas"];

// The enums must match the API's (contracts/openapi/coordination.v1.json): a new value fails to compile here.
const everyStatus = {
  open: true,
  inProgress: true,
  completed: true,
  deferred: true,
  canceled: true,
} satisfies Record<Schemas["CareTaskStatus"], true>;
const everyPriority = {
  urgent: true,
  high: true,
  medium: true,
  low: true,
} satisfies Record<Schemas["TaskPriority"], true>;
const everyType = {
  alertFollowUp: true,
  missedMilestoneFollowUp: true,
  manual: true,
} satisfies Record<Schemas["TaskType"], true>;

const id = "019AE1B0-0000-7000-8000-000000000001";

describe("the work queue's filters", () => {
  it("offer every value of the API's enums", () => {
    expect([...taskStatuses].sort()).toEqual(Object.keys(everyStatus).sort());
    expect([...taskPriorities].sort()).toEqual(
      Object.keys(everyPriority).sort(),
    );
    expect([...taskTypes].sort()).toEqual(Object.keys(everyType).sort());
  });
});

describe("taskQueueSearchSchema", () => {
  it("keeps valid params, normalized", () => {
    expect(
      taskQueueSearchSchema.parse({
        view: "overdue",
        layout: "list",
        status: "deferred,open,bogus",
        priority: "low,urgent",
        type: "manual",
        caseId: id,
        task: id,
      }),
    ).toEqual({
      view: "overdue",
      layout: "list",
      status: "open,deferred",
      priority: "urgent,low",
      type: "manual",
      caseId: id.toLowerCase(),
      task: id.toLowerCase(),
    });
  });

  it.each([
    { view: "mine" },
    { view: "everything" },
    { layout: "board" },
    { status: "open,inProgress,deferred" },
    { status: "bogus" },
    { priority: "" },
    { caseId: "not-a-guid" },
    { task: 42 },
  ])("falls back to the default for %j", (search) => {
    // Every param left out: JSON drops the undefined ones.
    expect(JSON.stringify(taskQueueSearchSchema.parse(search))).toBe("{}");
  });
});

describe("toTaskQueueQuery", () => {
  it.each([
    [undefined, { assignee: "me" }],
    ["dueSoon", { dueSoon: true }],
    ["overdue", { overdue: true }],
    ["unassigned", { unassigned: true }],
    ["team", {}],
  ] as const)("asks for the %s view", (view, expected) => {
    expect(toTaskQueueQuery({ view })).toEqual({
      ...expected,
      status: ["open", "inProgress", "deferred"],
    });
  });

  it("adds the filters that are set", () => {
    expect(
      toTaskQueueQuery({
        view: "team",
        status: "completed",
        priority: "urgent",
        type: "manual",
        caseId: "c",
      }),
    ).toEqual({
      status: ["completed"],
      priority: ["urgent"],
      type: ["manual"],
      caseId: "c",
    });
  });

  it("turns due soon into the API's window at the time of the request", () => {
    const now = Date.parse("2026-12-03T10:00:00Z");
    expect(toTaskListQuery({ dueSoon: true, status: ["open"] }, now)).toEqual({
      status: ["open"],
      overdue: false,
      dueBefore: "2026-12-03T14:00:00.000Z",
    });
    expect(toTaskListQuery({ assignee: "me" }, now)).toEqual({
      assignee: "me",
    });
  });

  it("leaves the default view out of the address", () => {
    expect(toViewParam("mine")).toBeUndefined();
    expect(toViewParam("team")).toBe("team");
  });

  it("tells when a filter narrows the view", () => {
    expect(hasTaskFilters({ view: "team", layout: "list", task: "t" })).toBe(
      false,
    );
    expect(hasTaskFilters({ priority: "low" })).toBe(true);
  });
});
