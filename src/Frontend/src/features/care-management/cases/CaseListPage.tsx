import { getRouteApi, Link } from "@tanstack/react-router";
import {
  ChevronLeftIcon,
  ChevronRightIcon,
  FolderHeartIcon,
} from "lucide-react";
import {
  caseStatuses,
  caseStatusLabels,
  maxCasePage,
} from "@/features/care-management/cases/case-list-search";
import type { CaseStatusFilter } from "@/features/care-management/cases/case-list-search";
import { EmptyState } from "@/shared/states/EmptyState";
import { Button } from "@/shared/ui/button";

const route = getRouteApi("/cases");

const statusOptions: readonly (CaseStatusFilter | undefined)[] = [
  undefined,
  ...caseStatuses,
];

function statusLabel(status: CaseStatusFilter | undefined): string {
  return status === undefined ? "All" : caseStatusLabels[status];
}

/**
 * SKELETON (M2, #54): the caseload list without cases. It shows how a list keeps its state in the address: the status
 * filter and the page are search params, read with `useSearch` and changed by navigating, never copied into
 * component state. Care Management (M3) replaces the empty state with the list from its API, keyed by the same
 * search params.
 */
export function CaseListPage() {
  const { status, page } = route.useSearch();
  const navigate = route.useNavigate();

  return (
    <div className="mx-auto flex w-full max-w-5xl flex-col gap-6">
      <header className="flex flex-col gap-1">
        <h1 className="text-3xl font-semibold tracking-tight">Cases</h1>
        <p className="text-muted-foreground">
          The filters and the page number are part of the address, so a link or
          a reload shows the same list.
        </p>
      </header>

      <div
        role="group"
        aria-label="Filter by status"
        className="flex flex-wrap gap-2"
      >
        {statusOptions.map((option) => (
          <Button
            key={option ?? "all"}
            size="sm"
            variant={option === status ? "default" : "outline"}
            aria-pressed={option === status}
            onClick={() => {
              void navigate({
                search: (previous) => ({
                  ...previous,
                  status: option,
                  page: 1,
                }),
              });
            }}
          >
            {statusLabel(option)}
          </Button>
        ))}
      </div>

      <EmptyState
        icon={FolderHeartIcon}
        title="No cases yet"
        description={`Showing ${statusLabel(status).toLowerCase()} cases, page ${String(page)}. The caseload arrives with Care Management (M3).`}
      />

      <nav
        aria-label="Pagination"
        className="flex items-center justify-between gap-4"
      >
        {page > 1 ? (
          <Button variant="outline" size="sm" asChild>
            <Link
              from="/cases"
              to="."
              search={(previous) => ({ ...previous, page: page - 1 })}
              activeOptions={{ exact: true }}
              rel="prev"
            >
              <ChevronLeftIcon aria-hidden="true" />
              Previous
            </Link>
          </Button>
        ) : (
          <Button variant="outline" size="sm" disabled>
            <ChevronLeftIcon aria-hidden="true" />
            Previous
          </Button>
        )}
        <p className="text-sm text-muted-foreground">Page {page}</p>
        {page < maxCasePage ? (
          <Button variant="outline" size="sm" asChild>
            <Link
              from="/cases"
              to="."
              search={(previous) => ({ ...previous, page: page + 1 })}
              activeOptions={{ exact: true }}
              rel="next"
            >
              Next
              <ChevronRightIcon aria-hidden="true" />
            </Link>
          </Button>
        ) : (
          <Button variant="outline" size="sm" disabled>
            Next
            <ChevronRightIcon aria-hidden="true" />
          </Button>
        )}
      </nav>
    </div>
  );
}
