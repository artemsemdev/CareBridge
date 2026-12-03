import * as z from "zod/mini";
import type {
  CaseStatus,
  operations,
} from "@/shared/api/generated/care-management";

/**
 * Every case status, in the order the filter shows them: the lifecycle order, which is also the API's `sort=status`
 * order. They are the API's `CaseStatus` values (`contracts/openapi/care-management.v1.json`); `api/cases.test.ts`
 * fails when the API adds or removes one.
 */
export const caseStatuses = [
  "open",
  "active",
  "onHold",
  "readmitted",
  "closed",
] as const satisfies readonly CaseStatus[];

export const caseStatusLabels: Record<CaseStatus, string> = {
  open: "Open",
  active: "Active",
  onHold: "On hold",
  readmitted: "Readmitted",
  closed: "Closed",
};

/** An order of the case list: the API's `sort` values (`GET /v1/cases?sort=`). */
export type CaseSort = NonNullable<
  NonNullable<operations["ListCases"]["parameters"]["query"]>["sort"]
>;

/**
 * Every order the API accepts: a field, ascending, or `-field`, descending; the API breaks ties by id. `api/cases.test.ts`
 * fails when the API adds or removes one.
 */
export const caseSorts = [
  "-dischargeDate",
  "dischargeDate",
  "-openedAt",
  "openedAt",
  "status",
  "-status",
] as const satisfies readonly CaseSort[];

/** The API's default order, newest discharge first: left out of the address and of the request. */
export const defaultCaseSort = "-dischargeDate" satisfies CaseSort;

/** A column the list sorts by: the field of a `sort` value. */
export type CaseSortField = "dischargeDate" | "openedAt" | "status";

export type SortDirection = "ascending" | "descending";

/** The column and direction of a `sort` value, as `aria-sort` names the direction. */
export function parseCaseSort(sort: CaseSort): {
  field: CaseSortField;
  direction: SortDirection;
} {
  return sort.startsWith("-")
    ? { field: sort.slice(1) as CaseSortField, direction: "descending" }
    : { field: sort as CaseSortField, direction: "ascending" };
}

/**
 * The order after activating a column's header: the other direction when the list is already sorted by that column,
 * else the column's first direction, newest first for the dates and the lifecycle order (open first) for the status.
 */
export function nextCaseSort(
  current: CaseSort,
  field: CaseSortField,
): CaseSort {
  const { field: currentField, direction } = parseCaseSort(current);
  const descending =
    currentField === field ? direction === "ascending" : field !== "status";
  return descending ? `-${field}` : field;
}

/**
 * A patient reference search as the API accepts it (`GET /v1/cases?patientRef=`): the start of a reference, `PT-`
 * followed by up to 10 digits, any case (`ListCasesEndpoint.PatientRefPrefix` in CareManagement.Api).
 */
export const patientRefPrefixPattern = /^PT-\d{0,10}$/i;

const isoDatePattern = /^\d{4}-\d{2}-\d{2}$/;

/**
 * The statuses of a `status` param (`active,onHold`): the known ones, each once, in the filter's order. An empty list
 * means every status.
 */
export function parseStatuses(value: string | undefined): CaseStatus[] {
  const requested = new Set((value ?? "").split(","));
  return caseStatuses.filter((status) => requested.has(status));
}

/** The `status` param for a list of statuses, or `undefined` (left out of the address) for none. */
export function formatStatuses(
  statuses: readonly CaseStatus[],
): string | undefined {
  const value = caseStatuses
    .filter((status) => statuses.includes(status))
    .join(",");
  return value === "" ? undefined : value;
}

/** A calendar date param (`2026-11-28`) that is a real date, else `undefined`. */
const dateParam = z.catch(
  z.optional(
    z.string().check(
      z.regex(isoDatePattern),
      z.refine((value) => !Number.isNaN(Date.parse(value))),
    ),
  ),
  undefined,
);

/**
 * The search params of `/cases`: the list's filters are the address, so a link, a bookmark or a reload shows the same
 * list (`/cases?status=active,onHold&dischargedFrom=2026-11-01&patientRef=PT-0001`). The router parses the query
 * string and then validates it with this schema. An invalid value falls back to "no filter" instead of failing the
 * page, and the router writes the corrected address back:
 *
 * - `status`: a comma-separated list of `CaseStatus` values; unknown ones are dropped, the rest normalized to the
 *   filter's order. One param rather than a JSON array, so the address stays readable.
 * - `dischargedFrom`, `dischargedTo`: calendar dates (`yyyy-MM-dd`), inclusive.
 * - `patientRef`: the start of a patient reference (`PT-0001`), upper-cased.
 * - `sort`: one of `caseSorts` (`/cases?sort=status`). The default, `-dischargeDate`, is left out of the address, so
 *   `/cases` and `/cases?sort=-dischargeDate` are the same list and the router writes back the shorter one.
 *
 * The list has no page param: the API pages with an opaque cursor, and the page loads more rows into the same list
 * ("Load more"), so a reload starts again at the first page of the same filters and sort.
 */
export const caseListSearchSchema = z.object({
  status: z.catch(
    z.optional(
      z.pipe(
        z.string(),
        z.transform((value) => formatStatuses(parseStatuses(value))),
      ),
    ),
    undefined,
  ),
  dischargedFrom: dateParam,
  dischargedTo: dateParam,
  patientRef: z.catch(
    z.optional(
      z.pipe(
        // The router parses a param that looks like JSON: `?patientRef=123` arrives as a number, which is invalid.
        z.string().check(z.regex(patientRefPrefixPattern)),
        z.transform((value) => value.toUpperCase()),
      ),
    ),
    undefined,
  ),
  sort: z.catch(
    z.optional(
      z.pipe(
        z.enum(caseSorts),
        z.transform((value) => toSortParam(value)),
      ),
    ),
    undefined,
  ),
});

/** The `sort` param for an order: `undefined` (left out of the address) for the default. */
export function toSortParam(sort: CaseSort): CaseSort | undefined {
  return sort === defaultCaseSort ? undefined : sort;
}

/** The validated search params of `/cases`, as `useSearch` returns them. */
export type CaseListSearch = z.output<typeof caseListSearchSchema>;

/** The list's filters as the API takes them (`GET /v1/cases`). */
export interface CaseFilters {
  status?: CaseStatus[];
  dischargedFrom?: string;
  dischargedTo?: string;
  patientRef?: string;
}

/**
 * The list's query as the API takes it, and as the list's query key holds it: the filters and the order, which is left
 * out when it is the default (the API's default is the same).
 */
export interface CaseListParams extends CaseFilters {
  sort?: CaseSort;
}

/** The API's query for the address's search params; params that are not set are left out. */
export function toCaseListParams(search: CaseListSearch): CaseListParams {
  const params: CaseListParams = toCaseFilters(search);
  if (search.sort !== undefined) {
    params.sort = search.sort;
  }
  return params;
}

/** The order of the address's search params, the default when it has none. */
export function caseSortOf(search: CaseListSearch): CaseSort {
  return search.sort ?? defaultCaseSort;
}

/** The API's filters for the address's search params; params that are not set are left out. */
export function toCaseFilters(search: CaseListSearch): CaseFilters {
  const filters: CaseFilters = {};
  const statuses = parseStatuses(search.status);
  if (statuses.length > 0) {
    filters.status = statuses;
  }
  if (search.dischargedFrom !== undefined) {
    filters.dischargedFrom = search.dischargedFrom;
  }
  if (search.dischargedTo !== undefined) {
    filters.dischargedTo = search.dischargedTo;
  }
  if (search.patientRef !== undefined) {
    filters.patientRef = search.patientRef;
  }
  return filters;
}

/** No filter at all: what "Clear filters" sets. The order stays as it is. */
export const noCaseFilters = {
  status: undefined,
  dischargedFrom: undefined,
  dischargedTo: undefined,
  patientRef: undefined,
} as const satisfies Record<keyof CaseFilters, undefined>;

/** What a patient reference search box holds: nothing, the start of `PT-`, a valid prefix, or something else. */
export function parsePatientRefSearch(
  text: string,
):
  | { state: "empty" | "incomplete" | "invalid"; value: undefined }
  | { state: "valid"; value: string } {
  const value = text.trim().toUpperCase();
  if (value === "") {
    return { state: "empty", value: undefined };
  }
  if ("PT-".startsWith(value)) {
    return { state: "incomplete", value: undefined };
  }
  return patientRefPrefixPattern.test(value)
    ? { state: "valid", value }
    : { state: "invalid", value: undefined };
}

/** True when any filter is set. */
export function hasFilters(search: CaseListSearch): boolean {
  return Object.keys(toCaseFilters(search)).length > 0;
}
