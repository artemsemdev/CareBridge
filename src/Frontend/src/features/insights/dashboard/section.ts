import type { UseQueryResult } from "@tanstack/react-query";

/**
 * What one part of the dashboard shows: a placeholder while its first read is pending, the problem with a way to try
 * again, or its data. Each part loads, fails and retries on its own, so one slow or failed read leaves the others.
 */
export type DashboardSection<Data> =
  | { status: "pending" }
  | { status: "error"; error: unknown; retry: () => void }
  | { status: "success"; data: Data };

/**
 * A query as a section. Data already on screen stays when a refetch fails (the next poll or push tries again), so a
 * section shows its error only when it has nothing else to show.
 */
export function toSection<Data>(
  query: UseQueryResult<Data>,
): DashboardSection<Data> {
  if (query.data !== undefined) {
    return { status: "success", data: query.data };
  }
  if (query.isError) {
    return {
      status: "error",
      error: query.error,
      retry: () => {
        void query.refetch();
      },
    };
  }
  return { status: "pending" };
}

const timeFormat = new Intl.DateTimeFormat("en-GB", {
  hour: "2-digit",
  minute: "2-digit",
  second: "2-digit",
  hourCycle: "h23",
  timeZone: "UTC",
});

/** The time the figures were computed at (`asOf`), in UTC like every time on the screens: "09:30:00 UTC". */
export function formatAsOf(iso: string): string {
  const time = Date.parse(iso);
  return Number.isNaN(time) ? iso : `${timeFormat.format(time)} UTC`;
}
