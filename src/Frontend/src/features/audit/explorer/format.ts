const instantFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  year: "numeric",
  hour: "2-digit",
  minute: "2-digit",
  second: "2-digit",
  hourCycle: "h23",
  timeZone: "UTC",
});

/** An instant from the API in UTC, to the second: "1 Dec 2026, 08:01:05 UTC". */
export function formatInstant(instant: string): string {
  const time = Date.parse(instant);
  return Number.isNaN(time) ? instant : `${instantFormat.format(time)} UTC`;
}

/** The start of an id, for a table cell: `019a8f3e`. The detail sheet shows the whole id. */
export function shortId(id: string): string {
  return id.slice(0, 8);
}
