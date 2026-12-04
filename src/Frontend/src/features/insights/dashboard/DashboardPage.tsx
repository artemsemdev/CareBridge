import { useIsFetching, useQuery, useQueryClient } from "@tanstack/react-query";
import { getRouteApi } from "@tanstack/react-router";
import {
  alertStatsQueryOptions,
  dashboardQueryOptions,
  insightsKeys,
  invalidateInsights,
  taskSlaQueryOptions,
  workloadQueryOptions,
} from "@/features/insights/api/insights";
import {
  dashboardRangeOf,
  toDashboardRangeParam,
} from "@/features/insights/dashboard/dashboard-range";
import { DashboardView } from "@/features/insights/dashboard/DashboardView";
import { toSection } from "@/features/insights/dashboard/section";
import { hasPermission } from "@/shared/auth/permissions";
import { useLiveConnectionState } from "@/shared/live";

const route = getRouteApi("/insights");

/**
 * The operations dashboard (`/insights`, #87), for `insights.read`: the insights API's key figures, the alerts per day
 * and the task SLA compliance of the range in the address (`?range=7d`, `dashboard-range.ts`), and the workload by
 * coordinator. The OpsManager lands here (`landingNavItem`).
 *
 * - **Parallel and light:** four small reads, started together (the route's loader starts them while the page's code
 *   loads); each part shows as soon as its own read answers, and fails on its own.
 * - **Freshness:** an alert or task push invalidates the figures a moment later (the live updates hook, #81); they also
 *   poll, every 30 seconds without the live connection and every 60 seconds with it (`insightsRefreshInterval`), and
 *   "Refresh" reads them all again. "Updated" is the API's `asOf`, the time the figures were computed at.
 */
export function DashboardPage() {
  const search = route.useSearch();
  const navigate = route.useNavigate();
  const user = route.useRouteContext({ select: (context) => context.user });
  const range = dashboardRangeOf(search);
  const queryClient = useQueryClient();
  const connection = useLiveConnectionState();
  const dashboard = useQuery(dashboardQueryOptions());
  const alertStats = useQuery(alertStatsQueryOptions(range));
  const taskSla = useQuery(taskSlaQueryOptions(range));
  const workload = useQuery(workloadQueryOptions());
  const fetching = useIsFetching({ queryKey: insightsKeys.all }) > 0;

  return (
    <DashboardView
      range={range}
      onRangeChange={(next) => {
        void navigate({
          search: (previous) => ({
            ...previous,
            range: toDashboardRangeParam(next),
          }),
        });
      }}
      subject={user.sub}
      links={{
        cases: hasPermission(user, "cases.read"),
        alerts: hasPermission(user, "alerts.read"),
        tasks: hasPermission(user, "coordination.read"),
      }}
      dashboard={toSection(dashboard)}
      alertStats={toSection(alertStats)}
      taskSla={toSection(taskSla)}
      workload={toSection(workload)}
      onRefresh={() => {
        void invalidateInsights(queryClient);
      }}
      refreshing={fetching}
      connection={connection}
    />
  );
}
