import { queryOptions } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { unwrap } from "@/shared/api";
import { insightsApi } from "@/shared/api/generated/insights";
import { getLiveConnectionState } from "@/shared/live";
import { dashboardRangeDates } from "@/features/insights/dashboard/dashboard-range";
import type { DashboardRange } from "@/features/insights/dashboard/dashboard-range";

/**
 * The query keys of the insights reads (`["insights", ...]`): the key figures, the two charts of a range, and the
 * workload. A range is the key's own (`"30d"`), not its dates: the request computes the dates from the time it is
 * sent, so the key stays the same while the clock moves (as the work queue's "due soon" does). Every push that can
 * change a figure invalidates `all` (`invalidateInsights`).
 */
export const insightsKeys = {
  all: ["insights"] as const,
  dashboard: () => ["insights", "dashboard"] as const,
  alertStats: (range: DashboardRange) =>
    ["insights", "alert-stats", range] as const,
  taskSla: (range: DashboardRange) => ["insights", "task-sla", range] as const,
  workload: () => ["insights", "workload"] as const,
  /** A case's timeline (#88), keyed by the categories chosen (none: every category), in the filter's order. */
  timeline: (caseId: string, categories: readonly string[]) =>
    ["insights", "timeline", caseId, { categories }] as const,
};

/**
 * How often the dashboard reads its figures again: every 30 seconds without the live connection (the polling fallback
 * of #81), and every 60 seconds with it. Unlike the queues, the dashboard polls even while pushes arrive: insights
 * pushes nothing of its own, and some of its figures move with the clock alone (a task becomes overdue when its due
 * time passes, an appointment leaves the 7-day window), with no event to push.
 */
export const insightsRefreshInterval = {
  disconnected: 30_000,
  connected: 60_000,
} as const;

function refetchInterval(): number {
  return getLiveConnectionState() === "connected"
    ? insightsRefreshInterval.connected
    : insightsRefreshInterval.disconnected;
}

/** What every insights read shares: the polling above, and a refetch when the window regains focus. */
const freshness = {
  staleTime: 10_000,
  refetchInterval,
  refetchOnWindowFocus: true,
} as const;

/** The key figures as of now (`GET /v1/insights/dashboard`): cases, alerts, tasks, milestones, appointments, risk. */
export function dashboardQueryOptions() {
  return queryOptions({
    queryKey: insightsKeys.dashboard(),
    queryFn: ({ signal }) =>
      unwrap(insightsApi.GET("/v1/insights/dashboard", { signal })),
    ...freshness,
  });
}

/** Alerts raised, acknowledged, escalated and resolved per UTC day and severity over the range (`GET alert-stats`). */
export function alertStatsQueryOptions(range: DashboardRange) {
  return queryOptions({
    queryKey: insightsKeys.alertStats(range),
    queryFn: ({ signal }) =>
      unwrap(
        insightsApi.GET("/v1/insights/alert-stats", {
          params: { query: dashboardRangeDates(range, Date.now()) },
          signal,
        }),
      ),
    ...freshness,
  });
}

/** Tasks completed on time and late per UTC day over the range, with the compliance rate (`GET task-sla`). */
export function taskSlaQueryOptions(range: DashboardRange) {
  return queryOptions({
    queryKey: insightsKeys.taskSla(range),
    queryFn: ({ signal }) =>
      unwrap(
        insightsApi.GET("/v1/insights/task-sla", {
          params: { query: dashboardRangeDates(range, Date.now()) },
          signal,
        }),
      ),
    ...freshness,
  });
}

/** Open and overdue tasks per assignee as of now, the busiest first and the unassigned last (`GET workload`). */
export function workloadQueryOptions() {
  return queryOptions({
    queryKey: insightsKeys.workload(),
    queryFn: ({ signal }) =>
      unwrap(insightsApi.GET("/v1/insights/workload", { signal })),
    ...freshness,
  });
}

/**
 * Marks every insights query stale and refetches the ones on screen. For the live updates hook (#81), which calls it
 * a moment after an alert or task push (insights consumes the same event on its own subscription, so it may lag the
 * push), and must not reach into `insightsKeys`.
 */
export function invalidateInsights(queryClient: QueryClient): Promise<void> {
  return queryClient.invalidateQueries({ queryKey: insightsKeys.all });
}

/** A failed read shows on the page, which reads again: the loader neither waits for it nor fails with it. */
function ignore(): void {
  // Nothing to do.
}

/**
 * Starts the dashboard's four reads, in parallel, without waiting for them: the route's loader calls it, so they run
 * while the page's code loads instead of after it. A read that is still fresh in the cache is not repeated.
 */
export function prefetchDashboard(
  queryClient: QueryClient,
  range: DashboardRange,
): void {
  void queryClient.query(dashboardQueryOptions()).catch(ignore);
  void queryClient.query(alertStatsQueryOptions(range)).catch(ignore);
  void queryClient.query(taskSlaQueryOptions(range)).catch(ignore);
  void queryClient.query(workloadQueryOptions()).catch(ignore);
}
