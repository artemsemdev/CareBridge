import * as z from "zod/mini";

/**
 * The case statuses a list can be filtered by, as they appear in the address (`?status=monitoring`). They follow
 * `CaseStatus` (Active, Monitoring, Completed, Closed; docs/architecture/event-contract-policy.md); M3 maps them to
 * the Care Management API's values when the list calls it.
 */
export const caseStatuses = [
  "active",
  "monitoring",
  "completed",
  "closed",
] as const;

export type CaseStatusFilter = (typeof caseStatuses)[number];

export const caseStatusLabels: Record<CaseStatusFilter, string> = {
  active: "Active",
  monitoring: "Monitoring",
  completed: "Completed",
  closed: "Closed",
};

/** The highest page number the address may ask for; anything above falls back to page 1. */
export const maxCasePage = 10_000;

/** The values the address leaves out (`stripSearchParams`), so `/cases` and `/cases?page=1` are the same list. */
export const caseListSearchDefaults = { page: 1 } as const;

/**
 * The search params of `/cases`: the list's filters and page are the address, so a link, a bookmark or a reload
 * shows the same list. The router parses the query string (`?status=monitoring&page=2`; numbers as JSON) and then
 * validates it with this schema. A value that is not valid falls back to its default instead of failing the page:
 * an unknown status means all statuses, a page that is not a whole number from 1 to `maxCasePage` means page 1.
 */
export const caseListSearchSchema = z.object({
  status: z.catch(z.optional(z.enum(caseStatuses)), undefined),
  page: z.catch(
    z._default(
      z.int().check(z.minimum(1), z.maximum(maxCasePage)),
      caseListSearchDefaults.page,
    ),
    caseListSearchDefaults.page,
  ),
});

/** The validated search params of `/cases`, as `useSearch` returns them. */
export type CaseListSearch = z.output<typeof caseListSearchSchema>;
