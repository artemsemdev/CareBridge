import {
  keepPreviousData,
  useInfiniteQuery,
  useQuery,
} from "@tanstack/react-query";
import { getRouteApi } from "@tanstack/react-router";
import {
  auditRecordListQueryOptions,
  chainVerificationQueryOptions,
} from "@/features/audit/api/audit-records";
import { toAuditRecordFilters } from "@/features/audit/explorer/audit-search";
import type { AuditSearch } from "@/features/audit/explorer/audit-search";
import { AuditLogView } from "@/features/audit/explorer/AuditLogView";
import type { ChainCheck } from "@/features/audit/explorer/AuditLogView";
import type { AuditRecordsState } from "@/features/audit/explorer/AuditRecords";
import { AuditRecordSheet } from "@/features/audit/explorer/AuditRecordSheet";
import { useTrailExport } from "@/features/audit/explorer/use-trail-export";
import { hasPermission } from "@/shared/auth/permissions";

const route = getRouteApi("/audit");

/**
 * The audit explorer (`/audit`, #88), for `audit.read`: the records, filtered by the address's search params, cursor-
 * paged with "Load more"; a record's detail in a sheet (`?record=<id>`). With `audit.verify` the chain is verified when
 * the page opens, and again on request; with `audit.export` a case's trail can be exported as CSV.
 */
export function AuditLogPage() {
  const search = route.useSearch();
  const navigate = route.useNavigate();
  const user = route.useRouteContext({ select: ({ user }) => user });
  const canVerify = hasPermission(user, "audit.verify");
  const canExport = hasPermission(user, "audit.export");

  const query = useInfiniteQuery({
    ...auditRecordListQueryOptions(toAuditRecordFilters(search)),
    placeholderData: keepPreviousData,
  });
  const verification = useQuery({
    ...chainVerificationQueryOptions(),
    enabled: canVerify,
  });
  const trailExport = useTrailExport();

  function change(next: Partial<AuditSearch>) {
    void navigate({ search: (previous) => ({ ...previous, ...next }) });
  }

  const records: AuditRecordsState = query.isPending
    ? { status: "pending" }
    : query.isError && !query.isFetchNextPageError
      ? {
          status: "error",
          error: query.error,
          retry: () => {
            void query.refetch();
          },
        }
      : {
          status: "success",
          records: query.data.pages.flatMap((page) => page.items),
          hasMore: query.hasNextPage,
          loadingMore: query.isFetchingNextPage,
          loadMoreError: query.isFetchNextPageError ? query.error : null,
          loadMore: () => {
            void query.fetchNextPage();
          },
        };

  const chain: ChainCheck | undefined = canVerify
    ? {
        verification: verification.isPending
          ? { status: "pending" }
          : verification.isError
            ? { status: "error", error: verification.error }
            : { status: "success", result: verification.data },
        verifying: verification.isFetching,
        verify: () => {
          void verification.refetch();
        },
      }
    : undefined;

  return (
    <>
      <AuditLogView
        search={search}
        onSearchChange={change}
        records={records}
        chain={chain}
        trailExport={canExport ? trailExport : undefined}
      />
      <AuditRecordSheet
        recordId={search.record}
        onClose={() => {
          change({ record: undefined });
        }}
        onShowCase={(caseId) => {
          change({ caseId, record: undefined });
        }}
      />
    </>
  );
}
