import { useSuspenseQuery } from "@tanstack/react-query";
import { getRouteApi, Link } from "@tanstack/react-router";
import { ArrowLeftIcon } from "lucide-react";
import { caseQueryOptions } from "@/features/care-management/api/cases";
import { CaseSummary } from "@/features/care-management/case-detail/CaseSummary";
import { Button } from "@/shared/ui/button";

const route = getRouteApi("/cases/$caseId");

/**
 * MINIMAL (#66): `/cases/$caseId`, the page a new case opens on after intake. It shows the case and the summary of
 * its activated care plan from the query cache, which the intake seeded with the API's answer, or else from
 * `GET /v1/cases/{id}` (the route's loader). #67 builds the full case detail here.
 */
export function CaseDetailPage() {
  const { caseId } = route.useParams();
  const { data } = useSuspenseQuery(caseQueryOptions(caseId));

  return (
    <div className="mx-auto flex w-full max-w-5xl flex-col gap-6">
      <Button variant="ghost" size="sm" className="self-start" asChild>
        <Link to="/cases">
          <ArrowLeftIcon aria-hidden="true" />
          All cases
        </Link>
      </Button>
      <CaseSummary caseItem={data} />
    </div>
  );
}
