const dateTimeFormat = new Intl.DateTimeFormat("en-GB", {
  day: "numeric",
  month: "short",
  year: "numeric",
  hour: "2-digit",
  minute: "2-digit",
  hourCycle: "h23",
  timeZone: "UTC",
});

/** A time for display, in UTC like the rest of the app: "3 Dec 2026, 08:00 UTC". */
export function formatUtcTime(iso: string): string {
  const time = Date.parse(iso);
  return Number.isNaN(time) ? iso : `${dateTimeFormat.format(time)} UTC`;
}

const minute = 60_000;
const hour = 60 * minute;
const day = 24 * hour;

/** How long ago `iso` was at `now`, in words: "just now", "5 min ago", "3 h ago", "2 days ago". */
export function formatAgo(iso: string, now: number): string {
  const ago = now - Date.parse(iso);
  if (Number.isNaN(ago)) {
    return iso;
  }
  if (ago < minute) {
    return "just now";
  }
  if (ago < hour) {
    return `${String(Math.floor(ago / minute))} min ago`;
  }
  if (ago < day) {
    return `${String(Math.floor(ago / hour))} h ago`;
  }
  const days = Math.floor(ago / day);
  return `${String(days)} ${days === 1 ? "day" : "days"} ago`;
}

/** The badge's text: the count, or "99+" beyond. */
export function formatBadgeCount(count: number): string {
  return count > 99 ? "99+" : String(count);
}
