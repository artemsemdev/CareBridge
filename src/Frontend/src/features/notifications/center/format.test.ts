import { describe, expect, it } from "vitest";
import {
  formatAgo,
  formatBadgeCount,
  formatUtcTime,
} from "@/features/notifications/center/format";
import {
  inboxSearchSchema,
  toNotificationListParams,
} from "@/features/notifications/center/inbox-search";

const now = Date.parse("2026-12-03T10:00:00Z");

describe("the notification center's texts", () => {
  it.each([
    ["2026-12-03T09:59:30Z", "just now"],
    ["2026-12-03T09:55:00Z", "5 min ago"],
    ["2026-12-03T07:00:00Z", "3 h ago"],
    ["2026-12-02T09:00:00Z", "1 day ago"],
    ["2026-11-30T09:00:00Z", "3 days ago"],
    ["not a time", "not a time"],
  ])("says %s was %s", (iso, text) => {
    expect(formatAgo(iso, now)).toBe(text);
  });

  it("formats the exact time in UTC and caps the badge", () => {
    expect(formatUtcTime("2026-12-03T08:05:00Z")).toBe("3 Dec 2026, 08:05 UTC");
    expect(formatBadgeCount(7)).toBe("7");
    expect(formatBadgeCount(120)).toBe("99+");
  });
});

describe("inboxSearchSchema", () => {
  it("keeps the unread view and drops anything else", () => {
    expect(inboxSearchSchema.parse({ unread: true })).toEqual({ unread: true });
    expect(inboxSearchSchema.parse({ unread: false })).toEqual({
      unread: undefined,
    });
    expect(inboxSearchSchema.parse({ unread: "yes" })).toEqual({
      unread: undefined,
    });
  });

  it("asks the API for the unread notifications only in that view", () => {
    expect(toNotificationListParams({ unread: true })).toEqual({
      unread: true,
    });
    expect(toNotificationListParams({})).toEqual({});
  });
});
