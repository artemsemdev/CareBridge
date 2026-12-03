const dateFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  year: "numeric",
  timeZone: "UTC",
});

/**
 * A calendar date from the API (`2026-11-28`, no time and no time zone) for display: "28 Nov 2026". It is formatted in
 * UTC, where `Date.parse` puts a date-only string, so the day never shifts with the viewer's time zone.
 */
export function formatCalendarDate(isoDate: string): string {
  const time = Date.parse(isoDate);
  return Number.isNaN(time) ? isoDate : dateFormat.format(time);
}

/**
 * Today's calendar date in UTC (`2026-12-03`), the clock the API's due dates follow: a milestone falls due at 00:00
 * UTC on its due date.
 */
export function todayIsoDate(now: Date = new Date()): string {
  return now.toISOString().slice(0, 10);
}
