import { describe, expect, it } from "vitest";
import {
  formatDayHeading,
  formatEntryTime,
  groupByDay,
  utcDayOf,
} from "@/features/insights/timeline/timeline-days";
import {
  sampleTimeline,
  timelineEntry,
} from "@/features/insights/testing/timeline-fixtures";

describe("utcDayOf", () => {
  it("is the UTC date of an instant with any offset", () => {
    expect(utcDayOf("2026-12-01T23:30:00-02:00")).toBe("2026-12-02");
    expect(utcDayOf("2026-12-01T08:01:05.120318+00:00")).toBe("2026-12-01");
  });
});

describe("groupByDay", () => {
  it("groups the entries by UTC day, keeping their order", () => {
    const days = groupByDay(sampleTimeline);

    expect(days.map(({ day, entries }) => [day, entries.length])).toEqual([
      ["2026-12-04", 4],
      ["2026-12-03", 2],
      ["2026-12-02", 1],
      ["2026-12-01", 2],
    ]);
    expect(days[0]?.entries[0]?.eventType).toBe("task-created");
  });

  it("continues a day across pages", () => {
    const first = timelineEntry(2, "task", "a", "2026-12-04T10:00:00Z", "a");
    const second = timelineEntry(1, "task", "b", "2026-12-04T09:00:00Z", "b");

    expect(groupByDay([first, second])).toHaveLength(1);
  });

  it("has no days without entries", () => {
    expect(groupByDay([])).toEqual([]);
  });
});

describe("formatDayHeading", () => {
  it("names today and yesterday", () => {
    expect(formatDayHeading("2026-12-04", "2026-12-04")).toBe("Today");
    expect(formatDayHeading("2026-12-03", "2026-12-04")).toBe("Yesterday");
  });

  it("writes an older day out in words", () => {
    expect(formatDayHeading("2026-12-01", "2026-12-04")).toBe(
      "Tuesday, 1 December 2026",
    );
  });

  it("keeps a value that is not a date", () => {
    expect(formatDayHeading("someday", "2026-12-04")).toBe("someday");
  });
});

describe("formatEntryTime", () => {
  it("is the time of day in UTC", () => {
    expect(formatEntryTime("2026-12-01T08:01:05.120318+00:00")).toBe(
      "08:01 UTC",
    );
    expect(formatEntryTime("2026-12-01T23:30:00-02:00")).toBe("01:30 UTC");
  });

  it("keeps a value that is not an instant", () => {
    expect(formatEntryTime("soon")).toBe("soon");
  });
});
