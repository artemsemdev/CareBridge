// The Care Management feature's public surface (src/features/README.md). M2 holds only the skeleton of the case list
// (#54); M3 builds the feature.
//
// Page components are not exported here: a route file imports its page from the page's own module
// (`@/features/care-management/cases/CaseListPage`), so that the router's code splitting can move the page into the
// route's chunk. Exported from here, it would land in the main bundle along with the search schema.
export {
  caseListSearchDefaults,
  caseListSearchSchema,
  caseStatuses,
} from "@/features/care-management/cases/case-list-search";
export type {
  CaseListSearch,
  CaseStatusFilter,
} from "@/features/care-management/cases/case-list-search";
