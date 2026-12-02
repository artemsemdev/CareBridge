import { createFileRoute, stripSearchParams } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import {
  caseListSearchDefaults,
  caseListSearchSchema,
} from "@/features/care-management";
import { CaseListPage } from "@/features/care-management/cases/CaseListPage";

/**
 * `/cases?status=&page=`: the caseload list (a skeleton until M3). The search params are validated by the feature's
 * schema, and the defaults are left out of the address.
 */
export const Route = createFileRoute("/cases")({
  staticData: { breadcrumb: "Cases" },
  validateSearch: caseListSearchSchema,
  search: { middlewares: [stripSearchParams(caseListSearchDefaults)] },
  beforeLoad: (options) => requireNavAccess("cases", options),
  component: CaseListPage,
});
