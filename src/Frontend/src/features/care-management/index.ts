// The Care Management feature's public surface (src/features/README.md): what the route options need before a page
// loads (search schemas, `queryOptions` for loaders) and what other features may use.
//
// Page components are not exported here: a route file imports its page from the page's own module
// (`@/features/care-management/cases/CaseListPage`), so that the router's code splitting can move the page into the
// route's chunk. Exported from here, it would land in the main bundle along with the search schema.
export {
  caseKeys,
  caseListQueryOptions,
  caseQueryOptions,
} from "@/features/care-management/api/cases";
export {
  carePlanKeys,
  carePlanQueryOptions,
} from "@/features/care-management/api/care-plan";
export { caseDetailSearchSchema } from "@/features/care-management/case-detail/case-detail-search";
export type { CaseDetailSearch } from "@/features/care-management/case-detail/case-detail-search";
export {
  caseListSearchSchema,
  caseStatuses,
} from "@/features/care-management/cases/case-list-search";
export type {
  CaseFilters,
  CaseListParams,
  CaseListSearch,
  CaseSort,
} from "@/features/care-management/cases/case-list-search";
