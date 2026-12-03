/**
 * Times on the Observations tab are shown in UTC, the clock the API records them in, and say so ("08:00 UTC"), like the
 * dates of the case page: a reading taken at 08:00 UTC reads the same for every viewer, and the record form takes its
 * time in UTC too.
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

const axisDateFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  timeZone: "UTC",
});

const axisTimeFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "UTC",
});

/** A reading's time for display: "3 Dec 2026, 08:00 UTC". */
export function formatReadingTime(iso: string): string {
  const time = Date.parse(iso);
  return Number.isNaN(time) ? iso : `${dateTimeFormat.format(time)} UTC`;
}

/** A time axis label: the day ("3 Dec"), or the day and the hour when the axis spans two days or less. */
export function formatAxisTime(time: number, withHours: boolean): string {
  return (withHours ? axisTimeFormat : axisDateFormat).format(time);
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
