import { useSuspenseQuery } from "@tanstack/react-query";
import { getRouteApi, Link } from "@tanstack/react-router";
import { ArrowLeftIcon } from "lucide-react";
import { caseQueryOptions } from "@/features/care-management/api/cases";
import { CarePlanTab } from "@/features/care-management/care-plan/CarePlanTab";
import {
  caseTabLabels,
  caseTabPermissions,
  caseTabs,
  defaultCaseTab,
  isCaseTab,
  toTabParam,
} from "@/features/care-management/case-detail/case-detail-search";
import type { CaseTab } from "@/features/care-management/case-detail/case-detail-search";
import { CaseHeader } from "@/features/care-management/case-detail/CaseHeader";
import { todayIsoDate } from "@/features/care-management/components/format";
import { OverviewTab } from "@/features/care-management/overview/OverviewTab";
import { defaultObservationRange, toRangeParam } from "@/features/monitoring";
// Not through the feature's index.ts: the tab and the alerts panel stay in this page's chunk
// (src/features/monitoring/index.ts).
import { CaseAlertsPanel } from "@/features/monitoring/alerts/CaseAlertsPanel";
import { CaseAlertsTab } from "@/features/monitoring/alerts/CaseAlertsTab";
import { ObservationsTab } from "@/features/monitoring/observations/ObservationsTab";
// The same for coordination's tabs (#82): they stay in this page's chunk.
import { CaseAppointmentsTab } from "@/features/coordination/appointments/CaseAppointmentsTab";
import { CaseTasksTab } from "@/features/coordination/tasks/CaseTasksTab";
// The same for insights' Timeline tab and audit's Audit tab (#88).
import { CaseAuditTab } from "@/features/audit/case/CaseAuditTab";
import {
  formatTimelineCategories,
  parseTimelineCategories,
} from "@/features/insights";
import { TimelineTab } from "@/features/insights/timeline/TimelineTab";
import { hasPermission } from "@/shared/auth/permissions";
import { Button } from "@/shared/ui/button";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/shared/ui/tabs";

const route = getRouteApi("/cases/$caseId");

/**
 * One case (`/cases/$caseId`, #67): its header, then its sections as tabs. The open tab is a search param
 * (`?tab=care-plan`, `case-detail-search.ts`), so a link or a reload opens the same section; switching tabs replaces
 * the history entry rather than adding one, so the back button leaves the case.
 *
 * - The case comes from the query cache, which the route's loader filled (or the intake seeded), with its ETag for the
 *   status changes on the Overview (`cases.write`, #210).
 * - Each tab is a module of its feature: `overview/` and `care-plan/` here. Observations is monitoring's
 *   (`ObservationsTab`, #74), shown only with `observations.read`: without it the tab is not listed, and a link to it
 *   opens the Overview. With `alerts.read` its side column starts with the case's alerts (`CaseAlertsPanel`, #75), which
 *   show a new alert without a reload; the Alerts tab (`CaseAlertsTab`, #305), listed with `alerts.read`, shows the
 *   same alerts and links to their triage in the alert queue. Only the open tab is
 *   mounted, so the care plan and the readings load when their tab opens. Tasks and Appointments are coordination's
 *   (`CaseTasksTab`, `CaseAppointmentsTab`, #82), listed with `coordination.read`; proposing and changing
 *   appointments needs `coordination.write`. Timeline is insights' (`TimelineTab`, #88), listed with `insights.read`,
 *   its category filter in the address (`?tab=timeline&category=alert,task`); Audit is audit's (`CaseAuditTab`), a link
 *   to the audit log filtered to the case, listed with `audit.read`.
 * - The tabs follow the WAI-ARIA tabs pattern (Radix UI): arrow keys, Home and End move between them.
 */
export function CaseDetailPage() {
  const { caseId } = route.useParams();
  const {
    tab: requestedTab = defaultCaseTab,
    range = defaultObservationRange,
    category,
  } = route.useSearch();
  const navigate = route.useNavigate();
  const canChangeStatus = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "cases.write"),
  });
  const canChangePlan = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "careplans.write"),
  });
  const user = route.useRouteContext({ select: ({ user }) => user });
  const canReadObservations = hasPermission(user, "observations.read");
  const canWriteCoordination = hasPermission(user, "coordination.write");
  const canRecordObservations = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "observations.record"),
  });
  const canReadAlerts = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "alerts.read"),
  });
  const visibleTabs = caseTabs.filter((value) => {
    const permission = caseTabPermissions[value];
    return permission === undefined || hasPermission(user, permission);
  });
  const tab = visibleTabs.includes(requestedTab)
    ? requestedTab
    : defaultCaseTab;
  const {
    data: { data: caseItem, etag },
  } = useSuspenseQuery(caseQueryOptions(caseId));
  const today = todayIsoDate();

  function openTab(next: CaseTab) {
    void navigate({
      search: (previous) => ({ ...previous, tab: toTabParam(next) }),
      replace: true,
    });
  }

  return (
    <div className="mx-auto flex w-full max-w-5xl flex-col gap-6">
      <Button variant="ghost" size="sm" className="self-start" asChild>
        <Link to="/cases">
          <ArrowLeftIcon aria-hidden="true" />
          All cases
        </Link>
      </Button>
      <CaseHeader caseItem={caseItem} />
      <Tabs
        value={tab}
        onValueChange={(value) => {
          if (isCaseTab(value)) {
            openTab(value);
          }
        }}
      >
        <TabsList variant="line" aria-label="Case sections">
          {visibleTabs.map((value) => (
            <TabsTrigger key={value} value={value}>
              {caseTabLabels[value]}
            </TabsTrigger>
          ))}
        </TabsList>
        <TabsContent value="overview">
          <OverviewTab
            caseItem={caseItem}
            etag={etag}
            canChangeStatus={canChangeStatus}
            today={today}
            onOpenCarePlan={() => {
              openTab("care-plan");
            }}
          />
        </TabsContent>
        <TabsContent value="care-plan">
          <CarePlanTab
            caseId={caseId}
            hasPlan={caseItem.carePlan !== null}
            canChange={canChangePlan}
            today={today}
          />
        </TabsContent>
        {canReadObservations && (
          <TabsContent value="observations">
            <ObservationsTab
              caseId={caseId}
              range={range}
              onRangeChange={(next) => {
                void navigate({
                  search: (previous) => ({
                    ...previous,
                    range: toRangeParam(next),
                  }),
                  replace: true,
                });
              }}
              canRecord={canRecordObservations}
              alertsPanel={
                canReadAlerts ? <CaseAlertsPanel caseId={caseId} /> : undefined
              }
            />
          </TabsContent>
        )}
        {canReadAlerts && (
          <TabsContent value="alerts">
            <CaseAlertsTab
              caseId={caseId}
              alerts={<CaseAlertsPanel caseId={caseId} />}
            />
          </TabsContent>
        )}
        {visibleTabs.includes("tasks") && (
          <TabsContent value="tasks">
            <CaseTasksTab caseId={caseId} subject={user.sub} />
          </TabsContent>
        )}
        {visibleTabs.includes("appointments") && (
          <TabsContent value="appointments">
            <CaseAppointmentsTab
              caseId={caseId}
              milestones={caseItem.carePlan?.milestones ?? []}
              canWrite={canWriteCoordination}
            />
          </TabsContent>
        )}
        {visibleTabs.includes("timeline") && (
          <TabsContent value="timeline">
            <TimelineTab
              caseId={caseId}
              categories={parseTimelineCategories(category)}
              onCategoriesChange={(next) => {
                void navigate({
                  search: (previous) => ({
                    ...previous,
                    category: formatTimelineCategories(next),
                  }),
                  replace: true,
                });
              }}
            />
          </TabsContent>
        )}
        {visibleTabs.includes("audit") && (
          <TabsContent value="audit">
            <CaseAuditTab caseId={caseId} />
          </TabsContent>
        )}
      </Tabs>
    </div>
  );
}
