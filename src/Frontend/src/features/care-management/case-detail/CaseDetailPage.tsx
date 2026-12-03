import { useSuspenseQuery } from "@tanstack/react-query";
import { getRouteApi, Link } from "@tanstack/react-router";
import { ArrowLeftIcon } from "lucide-react";
import { caseQueryOptions } from "@/features/care-management/api/cases";
import { CarePlanTab } from "@/features/care-management/care-plan/CarePlanTab";
import {
  caseTabLabels,
  caseTabs,
  defaultCaseTab,
  isCaseTab,
  placeholderCaseTabs,
  toTabParam,
} from "@/features/care-management/case-detail/case-detail-search";
import type { CaseTab } from "@/features/care-management/case-detail/case-detail-search";
import { CaseHeader } from "@/features/care-management/case-detail/CaseHeader";
import { PlaceholderTab } from "@/features/care-management/case-detail/PlaceholderTab";
import { todayIsoDate } from "@/features/care-management/components/format";
import { OverviewTab } from "@/features/care-management/overview/OverviewTab";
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
 * - Each tab is a module of the feature: `overview/`, `care-plan/`, and a shared placeholder for the tabs whose bounded
 *   context has not been rewritten yet. Only the open tab is mounted, so the care plan loads when its tab opens.
 * - The tabs follow the WAI-ARIA tabs pattern (Radix UI): arrow keys, Home and End move between them.
 */
export function CaseDetailPage() {
  const { caseId } = route.useParams();
  const { tab = defaultCaseTab } = route.useSearch();
  const navigate = route.useNavigate();
  const canChangeStatus = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "cases.write"),
  });
  const canChangePlan = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "careplans.write"),
  });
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
          {caseTabs.map((value) => (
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
        {placeholderCaseTabs.map((value) => (
          <TabsContent key={value} value={value}>
            <PlaceholderTab tab={value} />
          </TabsContent>
        ))}
      </Tabs>
    </div>
  );
}
