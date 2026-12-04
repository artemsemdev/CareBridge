import { describe, expect, it } from "vitest";
import {
  countAxis,
  labelledBars,
  stackSegments,
} from "@/features/insights/charts/bar-geometry";
import {
  alertDays,
  alertTotals,
  busiestDay,
  complianceRate,
  formatDay,
  formatPercent,
  formatShortDay,
  plural,
  slaDays,
  toCount,
  workloadRows,
} from "@/features/insights/charts/chart-data";
import {
  alertSeries,
  describeAlertDays,
  describeSla,
  describeWorkload,
} from "@/features/insights/charts/chart-text";
import {
  buildAlertStats,
  buildTaskSla,
  coraSubject,
  fixtureDay,
  sampleAlertActivity,
  sampleSlaActivity,
  sampleWorkloadItems,
} from "@/features/insights/testing/insights-fixtures";

const week = { from: fixtureDay(6), to: fixtureDay(0) };

describe("toCount", () => {
  it("reads the API's integers, which may arrive as strings", () => {
    expect(toCount(3)).toBe(3);
    expect(toCount("12")).toBe(12);
    expect(toCount(null)).toBe(0);
    expect(toCount(undefined)).toBe(0);
    expect(toCount("not a number")).toBe(0);
  });
});

describe("alert days", () => {
  const days = alertDays(
    buildAlertStats(week.from, week.to, sampleAlertActivity),
  );

  it("folds the API's rows into one entry per day, oldest first", () => {
    expect(days.map((day) => day.day)).toEqual([
      "2026-11-28",
      "2026-11-29",
      "2026-11-30",
      "2026-12-01",
      "2026-12-02",
      "2026-12-03",
      "2026-12-04",
    ]);
    expect(days[4]).toEqual({
      day: "2026-12-02",
      raised: { critical: 1, high: 2, medium: 2, low: 0 },
      totalRaised: 5,
      acknowledged: 3,
      escalated: 0,
      resolved: 4,
    });
  });

  it("totals the range and finds its busiest day", () => {
    expect(alertTotals(days)).toEqual({
      raised: { critical: 2, high: 4, medium: 4, low: 2 },
      totalRaised: 12,
      acknowledged: 5,
      escalated: 1,
      resolved: 6,
    });
    expect(busiestDay(days)?.day).toBe("2026-12-02");
    expect(busiestDay(alertDays(buildAlertStats(week.from, week.to)))).toBe(
      undefined,
    );
  });

  it("ignores a row without a severity in the stacks, but counts its changes", () => {
    const [day] = alertDays({
      from: "2026-12-04",
      to: "2026-12-04",
      days: [
        {
          day: "2026-12-04",
          severity: null,
          raised: 2,
          acknowledged: 1,
          escalated: 0,
          resolved: 0,
        },
      ],
    });
    expect(day?.totalRaised).toBe(0);
    expect(day?.acknowledged).toBe(1);
  });

  it("is described in words, with the busiest day and what was done", () => {
    expect(describeAlertDays(days, "7 days")).toBe(
      "12 alerts raised in the last 7 days: 2 critical, 4 high, 4 medium, 2 low. Busiest day: 2 Dec 2026, with 5. Over the same days, 5 acknowledged, 1 escalated and 6 resolved.",
    );
    expect(
      describeAlertDays(
        alertDays(buildAlertStats(week.from, week.to)),
        "7 days",
      ),
    ).toBe("No alerts were raised in the last 7 days.");
  });
});

describe("task SLA", () => {
  const sla = buildTaskSla(week.from, week.to, sampleSlaActivity);

  it("lists the days oldest first, with the rate as a share", () => {
    expect(slaDays(sla).at(-2)).toEqual({
      day: "2026-12-03",
      onTime: 3,
      late: 2,
    });
    expect(complianceRate(sla)).toBeCloseTo(10 / 12);
    expect(complianceRate(buildTaskSla(week.from, week.to))).toBeNull();
    expect(formatPercent(10 / 12)).toBe("83 %");
  });

  it("is described in words, or said to have no rate without completed tasks", () => {
    expect(describeSla(slaDays(sla), complianceRate(sla), "7 days")).toBe(
      "83 % of the 12 tasks completed in the last 7 days met their due time: 10 on time, 2 late. Most late in a day: 2, on 3 Dec 2026.",
    );
    const onTimeOnly = buildTaskSla(week.from, week.to, {
      [fixtureDay(0)]: { onTime: 1, late: 0 },
    });
    expect(
      describeSla(slaDays(onTimeOnly), complianceRate(onTimeOnly), "7 days"),
    ).toBe(
      "100 % of the 1 task completed in the last 7 days met their due time: 1 on time, 0 late.",
    );
    expect(describeSla([], null, "30 days")).toBe(
      "No tasks were completed in the last 30 days, so there is no compliance rate yet.",
    );
  });
});

describe("workload", () => {
  const rows = workloadRows(sampleWorkloadItems, coraSubject);

  it("names the user's own row You, the unassigned row, and the others by the start of their user id", () => {
    expect(rows.map((row) => [row.label, row.fullLabel])).toEqual([
      ["User fd58f362…", "User fd58f362-0000-4000-8000-0000000a0002"],
      ["You", "You"],
      ["User 9b906d13…", "User 9b906d13-0000-4000-8000-0000000a0003"],
      ["Unassigned", "Unassigned"],
    ]);
    expect(
      workloadRows(
        [{ assigneeUserId: "ab12", openTasks: 1, overdueTasks: 0 }],
        "",
      )[0]?.label,
    ).toBe("User ab12");
  });

  it("is described in words", () => {
    expect(describeWorkload(rows)).toBe(
      "14 open tasks, 4 overdue. 3 assignees; the busiest is User fd58f362…, with 5 open and 2 overdue. 3 unassigned, 1 of them overdue.",
    );
    expect(describeWorkload(rows.slice(1, 2))).toBe(
      "4 open tasks, 1 overdue. 1 assignee; the busiest is you, with 4 open and 1 overdue.",
    );
    expect(describeWorkload([])).toBe(
      "No open tasks: nobody has work waiting.",
    );
  });
});

describe("bar geometry", () => {
  it("rounds the count axis up to whole steps", () => {
    expect(countAxis(0)).toEqual({ max: 1, ticks: [0, 1] });
    expect(countAxis(3)).toEqual({ max: 3, ticks: [0, 1, 2, 3] });
    expect(countAxis(5)).toEqual({ max: 6, ticks: [0, 2, 4, 6] });
    expect(countAxis(17)).toEqual({ max: 20, ticks: [0, 5, 10, 15, 20] });
    expect(countAxis(230).ticks.at(-1)).toBe(300);
  });

  it("labels the newest bar and every n-th one back, at most seven", () => {
    expect([...labelledBars(3)].sort((a, b) => a - b)).toEqual([0, 1, 2]);
    expect([...labelledBars(30)].sort((a, b) => a - b)).toEqual([
      4, 9, 14, 19, 24, 29,
    ]);
    expect(labelledBars(90).size).toBeLessThanOrEqual(7);
    expect(labelledBars(90).has(89)).toBe(true);
  });

  it("stacks a bar's series bottom up, leaving out the empty ones", () => {
    expect(
      stackSegments(
        { key: "d", label: "d", values: { critical: 1, high: 0, medium: 2 } },
        alertSeries,
      ).map(({ entry, start, end }) => [entry.key, start, end]),
    ).toEqual([
      ["critical", 0, 1],
      ["medium", 1, 3],
    ]);
  });
});

describe("formats", () => {
  it("formats UTC days and counted nouns", () => {
    expect(formatShortDay("2026-12-04")).toBe("4 Dec");
    expect(formatDay("2026-12-04")).toBe("4 Dec 2026");
    expect(plural(1, "alert")).toBe("1 alert");
    expect(plural(2, "alert")).toBe("2 alerts");
  });
});
