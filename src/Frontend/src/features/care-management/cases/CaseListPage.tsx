import { keepPreviousData, useInfiniteQuery } from "@tanstack/react-query";
import { getRouteApi } from "@tanstack/react-router";
import { FolderHeartIcon, SearchXIcon } from "lucide-react";
import { caseListQueryOptions } from "@/features/care-management/api/cases";
import { CaseFilters } from "@/features/care-management/cases/CaseFilters";
import type { SearchChangeOptions } from "@/features/care-management/cases/CaseFilters";
import {
  caseSortOf,
  hasFilters,
  noCaseFilters,
  toCaseListParams,
  toSortParam,
} from "@/features/care-management/cases/case-list-search";
import type { CaseListSearch } from "@/features/care-management/cases/case-list-search";
import { CaseTable } from "@/features/care-management/cases/CaseTable";
import { NewCaseSheet } from "@/features/care-management/intake/NewCaseSheet";
import { hasPermission } from "@/shared/auth/permissions";
import { EmptyState } from "@/shared/states/EmptyState";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

const route = getRouteApi("/cases/");

/**
 * The caseload (`/cases`, #66): the Care Management API's case list in a table, with its filters in the address.
 *
 * - **Filters** (status, discharge date range, patient reference) are search params (`caseListSearchSchema`): the
 *   page reads them with `useSearch` and changes them by navigating, so a link, the back button or a reload restores
 *   them. Each combination of filters is its own cached query.
 * - **Sort**: the discharge date, opened date and status headers sort the list (the API sorts it, `GET /v1/cases?sort=`).
 *   The order is the `sort` search param, beside the filters, so it also survives a reload; the default order (newest
 *   discharge first) is left out of the address. Clearing the filters keeps the order.
 * - **Pagination** follows the API's cursor: the first page, then "Load more" appends the next one to the same table,
 *   until the API says there is no more. The cursor is opaque and only goes forward, and the API has no total, so
 *   there are no page numbers to show or link to.
 * - **States**: a skeleton while the first page loads, the problem details of a failed request with "Try again", and an
 *   empty state that says whether the caseload is empty or the filters match nothing.
 * - **New case** (`cases.write`, care coordinators) opens the intake form in a sheet.
 */
export function CaseListPage() {
  const search = route.useSearch();
  const navigate = route.useNavigate();
  const canOpenCases = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "cases.write"),
  });
  const query = useInfiniteQuery({
    ...caseListQueryOptions(toCaseListParams(search)),
    // While new filters or a new order load, the table keeps the previous rows (marked busy) instead of flashing a skeleton.
    placeholderData: keepPreviousData,
  });
  const cases = query.data?.pages.flatMap((page) => page.items) ?? [];

  function changeSearch(
    change: Partial<CaseListSearch>,
    options?: SearchChangeOptions,
  ) {
    void navigate({
      search: (previous) => ({ ...previous, ...change }),
      replace: options?.replace ?? false,
    });
  }

  return (
    <div className="mx-auto flex w-full max-w-5xl flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex flex-col gap-1">
          <h1 className="text-3xl font-semibold tracking-tight">Cases</h1>
          <p className="text-muted-foreground">
            Post-discharge cases. Sort by a column heading; the filters and the
            order are part of the address, so a link or a reload shows the same
            list.
          </p>
        </div>
        {canOpenCases && <NewCaseSheet />}
      </header>

      <CaseFilters search={search} onSearchChange={changeSearch} />

      {query.isPending ? (
        <LoadingSkeleton variant="table" rows={5} label="Loading cases…" />
      ) : query.isError && !query.isFetchNextPageError ? (
        <ProblemDetailsAlert
          problem={toProblemDetails(query.error)}
          action={
            <Button
              variant="outline"
              size="sm"
              onClick={() => {
                void query.refetch();
              }}
            >
              Try again
            </Button>
          }
        />
      ) : cases.length === 0 ? (
        hasFilters(search) ? (
          <EmptyState
            icon={SearchXIcon}
            title="No cases match these filters"
            description="Change or clear the filters to see more cases."
            action={
              <Button
                variant="outline"
                onClick={() => {
                  changeSearch(noCaseFilters);
                }}
              >
                Clear filters
              </Button>
            }
          />
        ) : (
          <EmptyState
            icon={FolderHeartIcon}
            title="No cases yet"
            description={
              canOpenCases
                ? "Open the first case with New case."
                : "Cases appear here once a care coordinator opens them."
            }
          />
        )
      ) : (
        <div className="flex flex-col gap-4">
          <CaseTable
            cases={cases}
            sort={caseSortOf(search)}
            onSortChange={(sort) => {
              changeSearch({ sort: toSortParam(sort) });
            }}
            busy={query.isPlaceholderData}
          />
          <div className="flex flex-wrap items-center justify-between gap-4">
            <p
              role="status"
              aria-live="polite"
              className="text-sm text-muted-foreground"
            >
              {query.hasNextPage
                ? `Showing the first ${String(cases.length)} cases.`
                : `Showing all ${String(cases.length)} ${cases.length === 1 ? "case" : "cases"}.`}
            </p>
            {query.hasNextPage && (
              <Button
                variant="outline"
                disabled={query.isFetchingNextPage}
                onClick={() => {
                  void query.fetchNextPage();
                }}
              >
                {query.isFetchingNextPage ? "Loading more…" : "Load more"}
              </Button>
            )}
          </div>
          {query.isFetchNextPageError && (
            <ProblemDetailsAlert problem={toProblemDetails(query.error)} />
          )}
        </div>
      )}
    </div>
  );
}
