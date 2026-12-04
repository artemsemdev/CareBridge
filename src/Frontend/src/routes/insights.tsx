import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import {
  dashboardRangeOf,
  dashboardSearchSchema,
  prefetchDashboard,
} from "@/features/insights";
import { DashboardPage } from "@/features/insights/dashboard/DashboardPage";

/**
 * `/insights?range=`: the operations dashboard (#87), for `insights.read`, and the OpsManager's landing page. The search
 * param is the charts' date range (7, 30 or 90 days), validated by the feature's schema. The loader starts the four reads
 * without waiting for them, so they run while the page's code loads; the page shows each part as its read answers.
 */
export const Route = createFileRoute("/insights")({
  staticData: { breadcrumb: "Insights" },
  validateSearch: dashboardSearchSchema,
  loaderDeps: ({ search }) => ({ range: dashboardRangeOf(search) }),
  beforeLoad: (options) => requireNavAccess("insights", options),
  loader: ({ context, deps }) => {
    prefetchDashboard(context.queryClient, deps.range);
  },
  component: DashboardPage,
});
