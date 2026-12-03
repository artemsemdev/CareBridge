import { createFileRoute } from "@tanstack/react-router";
import {
  caseDetailSearchSchema,
  caseQueryOptions,
} from "@/features/care-management";
import { CaseDetailPage } from "@/features/care-management/case-detail/CaseDetailPage";

/**
 * `/cases/$caseId?tab=`: one case, its sections as tabs; the open tab is the `tab` search param (Overview without
 * one). The loader reads the case through the query cache, so a case the intake just opened (whose answer seeded the
 * cache) shows at once, and a deep link or a reload fetches it. The guard is the parent route's (`cases.tsx`).
 */
export const Route = createFileRoute("/cases/$caseId")({
  validateSearch: caseDetailSearchSchema,
  staticData: { breadcrumb: "Case" },
  loader: ({ context, params }) =>
    context.queryClient.query(caseQueryOptions(params.caseId)),
  component: CaseDetailPage,
});
