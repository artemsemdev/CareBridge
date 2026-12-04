import type { TimelineEntry } from "@/shared/api/generated/insights";

/** The entries of one UTC day, newest first as the API sends them. */
export interface TimelineDay {
  /** The UTC calendar date, `2026-12-01`. */
  day: string;
  entries: TimelineEntry[];
}

const dayMs = 24 * 60 * 60 * 1000;

/** The UTC calendar date of an instant from the API (`2026-12-01T08:01:05.12+00:00` → `2026-12-01`). */
export function utcDayOf(instant: string): string {
  const time = Date.parse(instant);
  return Number.isNaN(time)
    ? instant.slice(0, 10)
    : new Date(time).toISOString().slice(0, 10);
}

/**
 * The entries grouped by UTC day, in the order they come (the API's: newest first). A day continues across pages: the
 * first entry of the next page joins the last day of the page before when it has the same date.
 */
export function groupByDay(entries: readonly TimelineEntry[]): TimelineDay[] {
  const days: TimelineDay[] = [];
  for (const entry of entries) {
    const day = utcDayOf(entry.occurredAt);
    const last = days.at(-1);
    if (last?.day === day) {
      last.entries.push(entry);
    } else {
      days.push({ day, entries: [entry] });
    }
  }
  return days;
}

const dayHeadingFormat = new Intl.DateTimeFormat("en-GB", {
  weekday: "long",
  day: "numeric",
  month: "long",
  year: "numeric",
  timeZone: "UTC",
});

const timeFormat = new Intl.DateTimeFormat("en-GB", {
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "UTC",
});

/**
 * A day's heading: "Today", "Yesterday" or the date in words ("Tuesday, 1 December 2026"), in UTC like the case page's
 * other dates. `today` is the current UTC date (`2026-12-04`).
 */
export function formatDayHeading(day: string, today: string): string {
  const time = Date.parse(`${day}T00:00:00Z`);
  if (Number.isNaN(time)) {
    return day;
  }
  if (day === today) {
    return "Today";
  }
  if (utcDayOf(new Date(time + dayMs).toISOString()) === today) {
    return "Yesterday";
  }
  return dayHeadingFormat.format(time);
}

/** An entry's time of day in UTC: "08:01 UTC". */
export function formatEntryTime(instant: string): string {
  const time = Date.parse(instant);
  return Number.isNaN(time) ? instant : `${timeFormat.format(time)} UTC`;
}
