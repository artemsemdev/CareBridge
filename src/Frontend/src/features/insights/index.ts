// The Insights feature's public surface (src/features/README.md): what the route options and the live updates hook
// (#81) need. The dashboard page is imported from its own module, so that it stays in its route's chunk.
export {
  insightsKeys,
  invalidateInsights,
  prefetchDashboard,
} from "@/features/insights/api/insights";
export {
  dashboardRangeOf,
  dashboardSearchSchema,
} from "@/features/insights/dashboard/dashboard-range";
export {
  formatTimelineCategories,
  parseTimelineCategories,
  timelineCategories,
} from "@/features/insights/timeline/timeline-categories";
export type {
  DashboardRange,
  DashboardSearch,
} from "@/features/insights/dashboard/dashboard-range";
