import { RefreshCwIcon } from "lucide-react";
import { useId } from "react";
import { AlertsPerDayChart } from "@/features/insights/charts/AlertsPerDayChart";
import { workloadRows } from "@/features/insights/charts/chart-data";
import { TaskSlaChart } from "@/features/insights/charts/TaskSlaChart";
import { WorkloadChart } from "@/features/insights/charts/WorkloadChart";
import { dashboardRangeLabels } from "@/features/insights/dashboard/dashboard-range";
import type { DashboardRange } from "@/features/insights/dashboard/dashboard-range";
import { KpiCards } from "@/features/insights/dashboard/KpiCards";
import type { KpiLinks } from "@/features/insights/dashboard/KpiCards";
import { RangeSelector } from "@/features/insights/dashboard/RangeSelector";
import { formatAsOf } from "@/features/insights/dashboard/section";
import type { DashboardSection } from "@/features/insights/dashboard/section";
import { SectionState } from "@/features/insights/dashboard/SectionState";
import type {
  AlertStatsResponse,
  DashboardSummary,
  TaskSlaResponse,
  WorkloadResponse,
} from "@/shared/api/generated/insights";
import type { LiveConnectionState } from "@/shared/live";
import { Button } from "@/shared/ui/button";

export interface DashboardViewProps {
  range: DashboardRange;
  onRangeChange: (range: DashboardRange) => void;
  /** The signed-in user's subject: their own row of the workload is "You". */
  subject: string;
  links: KpiLinks;
  dashboard: DashboardSection<DashboardSummary>;
  alertStats: DashboardSection<AlertStatsResponse>;
  taskSla: DashboardSection<TaskSlaResponse>;
  workload: DashboardSection<WorkloadResponse>;
  /** Reads every part again now. */
  onRefresh: () => void;
  /** A read is under way: the refresh button says so. */
  refreshing: boolean;
  /** The live connection (#81): with it, alert and task changes refresh the figures; without, they poll. */
  connection: LiveConnectionState;
}

const freshness: Record<LiveConnectionState, string> = {
  connected: "Live: alert and task changes refresh the figures.",
  reconnecting: "Reconnecting: the figures refresh every 30 seconds.",
  disconnected: "Not live: the figures refresh every 30 seconds.",
};

/**
 * The operations dashboard (#87) without the router: the key figures as of `asOf`, with the time they were computed,
 * and the charts of the chosen range. The page (`DashboardPage`) reads the address and the API; the stories render
 * this with fixed data.
 */
export function DashboardView({
  range,
  onRangeChange,
  subject,
  links,
  dashboard,
  alertStats,
  taskSla,
  workload,
  onRefresh,
  refreshing,
  connection,
}: DashboardViewProps) {
  const id = useId();
  const rangeLabel = dashboardRangeLabels[range];
  return (
    <div
      className="mx-auto flex w-full max-w-6xl flex-col gap-8"
      data-dashboard-ready={
        [dashboard, alertStats, taskSla, workload].every(
          (section) => section.status !== "pending",
        ) || undefined
      }
    >
      <header className="flex flex-col gap-4 md:flex-row md:items-start md:justify-between">
        <div className="flex min-w-0 flex-1 flex-col gap-1">
          <h1 className="text-3xl font-semibold tracking-tight">Insights</h1>
          <p className="max-w-2xl text-muted-foreground">
            The operations dashboard: caseload, alerts, tasks and their trends,
            computed from the events of every context. All data is synthetic.
          </p>
        </div>
        <div className="flex shrink-0 flex-col items-start gap-1 text-sm md:items-end">
          <Button variant="outline" size="sm" onClick={onRefresh}>
            <RefreshCwIcon
              aria-hidden="true"
              className={refreshing ? "motion-safe:animate-spin" : undefined}
            />
            {refreshing ? "Refreshing…" : "Refresh"}
          </Button>
          {dashboard.status === "success" && (
            <p className="text-muted-foreground">
              Updated{" "}
              <time dateTime={dashboard.data.asOf}>
                {formatAsOf(dashboard.data.asOf)}
              </time>
            </p>
          )}
          <p className="text-xs text-muted-foreground">
            {freshness[connection]}
          </p>
        </div>
      </header>

      <section aria-labelledby={`${id}-kpis`} className="flex flex-col gap-4">
        <h2 id={`${id}-kpis`} className="text-lg font-semibold">
          Key figures
        </h2>
        <SectionState
          section={dashboard}
          variant="cards"
          loadingLabel="Loading the key figures…"
        >
          {(summary) => <KpiCards summary={summary} links={links} />}
        </SectionState>
      </section>

      <section aria-labelledby={`${id}-trends`} className="flex flex-col gap-4">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 id={`${id}-trends`} className="text-lg font-semibold">
            Trends over the last {rangeLabel}
          </h2>
          <RangeSelector value={range} onChange={onRangeChange} />
        </div>
        <div className="grid gap-4 lg:grid-cols-2">
          <SectionState
            section={alertStats}
            loadingLabel="Loading alerts per day…"
          >
            {(stats) => (
              <AlertsPerDayChart stats={stats} rangeLabel={rangeLabel} />
            )}
          </SectionState>
          <SectionState
            section={taskSla}
            loadingLabel="Loading task SLA compliance…"
          >
            {(sla) => <TaskSlaChart sla={sla} rangeLabel={rangeLabel} />}
          </SectionState>
        </div>
      </section>

      <section
        aria-labelledby={`${id}-workload`}
        className="flex flex-col gap-4"
      >
        <h2 id={`${id}-workload`} className="text-lg font-semibold">
          Workload now
        </h2>
        <SectionState section={workload} loadingLabel="Loading the workload…">
          {(response) => (
            <WorkloadChart rows={workloadRows(response.items, subject)} />
          )}
        </SectionState>
      </section>
    </div>
  );
}
