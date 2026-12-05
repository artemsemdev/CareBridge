const resetTimeFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  year: "numeric",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "UTC",
});

/** A reset time for display, in UTC like the rest of the app: "5 Dec 2026, 06:00 UTC". */
export function formatResetTime(iso: string): string {
  return `${resetTimeFormat.format(Date.parse(iso))} UTC`;
}
