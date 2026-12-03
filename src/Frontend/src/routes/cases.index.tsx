import { createFileRoute } from "@tanstack/react-router";
import { caseListSearchSchema } from "@/features/care-management";
import { CaseListPage } from "@/features/care-management/cases/CaseListPage";

/**
 * `/cases?status=&dischargedFrom=&dischargedTo=&patientRef=&sort=`: the caseload. The search params are the list's
 * filters and order, validated by the feature's schema; the guard is the parent route's (`cases.tsx`).
 */
export const Route = createFileRoute("/cases/")({
  validateSearch: caseListSearchSchema,
  component: CaseListPage,
});
