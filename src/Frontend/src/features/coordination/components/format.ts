/**
 * Times on the coordination screens are shown in UTC, the clock the API records them in, and say so ("08:00 UTC"),
 * like the case page and the Observations tab: a due date reads the same for every viewer.
 */
const dateTimeFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  year: "numeric",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "UTC",
});

/** A time for display: "3 Dec 2026, 08:00 UTC". */
export function formatUtcTime(iso: string): string {
  const time = Date.parse(iso);
  return Number.isNaN(time) ? iso : `${dateTimeFormat.format(time)} UTC`;
}

const minute = 60_000;
const hour = 60 * minute;
const day = 24 * hour;

/** A span of time in words, rounded down to its largest unit: "45 min", "3 h", "2 days"; under a minute "1 min". */
export function formatSpan(ms: number): string {
  const span = Math.abs(ms);
  if (span < hour) {
    return `${String(Math.max(1, Math.floor(span / minute)))} min`;
  }
  if (span < 2 * day) {
    return `${String(Math.floor(span / hour))} h`;
  }
  return `${String(Math.floor(span / day))} days`;
}

/** A time as the value of an `<input type="datetime-local">` read as UTC: `2026-12-03T10:00`. */
export function toUtcInputValue(time: Date): string {
  return time.toISOString().slice(0, 16);
}

/** The value of an `<input type="datetime-local">` read as UTC, as a timestamp, or `NaN` when it is not a time. */
export function parseUtcInputValue(value: string): number {
  return /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,3})?)?$/.test(value)
    ? Date.parse(`${value}Z`)
    : Number.NaN;
}
