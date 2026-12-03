import { createFileRoute } from "@tanstack/react-router";
import { caseQueryOptions } from "@/features/care-management";
import { CaseDetailPage } from "@/features/care-management/case-detail/CaseDetailPage";

/**
 * `/cases/$caseId`: one case. The loader reads it through the query cache, so a case the intake just opened (whose
 * answer seeded the cache) shows at once, and a deep link or a reload fetches it. MINIMAL until #67.
 */
export const Route = createFileRoute("/cases/$caseId")({
  staticData: { breadcrumb: "Case" },
  loader: ({ context, params }) =>
    context.queryClient.query(caseQueryOptions(params.caseId)),
  component: CaseDetailPage,
});
