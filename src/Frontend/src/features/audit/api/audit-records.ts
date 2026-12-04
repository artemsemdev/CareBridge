import {
  infiniteQueryOptions,
  mutationOptions,
  queryOptions,
} from "@tanstack/react-query";
import { createQueryKeys, unwrap } from "@/shared/api";
import { auditApi } from "@/shared/api/generated/audit";
import type { AuditRecordFilters } from "@/features/audit/explorer/audit-search";
import {
  fileSaver,
  fileNameFromDisposition,
} from "@/features/audit/api/file-saver";

/** The audit records (`["audit", "audit-records", ...]`): the lists by filters, and one record by id. */
export const auditRecordKeys = createQueryKeys<AuditRecordFilters>(
  "audit",
  "audit-records",
);

/** The chain's verification: one key, so "Verify again" refetches it and every reader sees the same result. */
export const chainVerificationKey = ["audit", "chain-verification"] as const;

/** Records per page: the API's default. */
export const auditPageSize = 25;

/**
 * The audit log, newest first (`GET /v1/audit-records`, `audit.read`): summaries without the payload, one page per
 * cursor. Changing a filter is another query, which starts at the first page, as the API requires. The log only grows,
 * and an auditor reads what was there when they looked: no polling, a refetch on window focus once a minute old.
 */
export function auditRecordListQueryOptions(filters: AuditRecordFilters) {
  return infiniteQueryOptions({
    queryKey: auditRecordKeys.list(filters),
    queryFn: ({ pageParam, signal }) =>
      unwrap(
        auditApi.GET("/v1/audit-records", {
          params: {
            query: { ...filters, cursor: pageParam, pageSize: auditPageSize },
          },
          signal,
        }),
      ),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (lastPage) =>
      lastPage.hasMore && lastPage.nextCursor !== null
        ? lastPage.nextCursor
        : undefined,
    staleTime: 60_000,
  });
}

/** One record with its payload and its hashes (`GET /v1/audit-records/{id}`, `audit.read`). Records never change. */
export function auditRecordQueryOptions(id: string) {
  return queryOptions({
    queryKey: auditRecordKeys.detail(id),
    queryFn: ({ signal }) =>
      unwrap(
        auditApi.GET("/v1/audit-records/{id}", {
          params: { path: { id } },
          signal,
        }),
      ),
    staleTime: Number.POSITIVE_INFINITY,
  });
}

/**
 * The chain's verification (`GET /v1/audit-records:verify`, `audit.verify`): the API recomputes every hash in sequence
 * order, so it is read once when the explorer opens and again on "Verify again", never in the background. The answer
 * says when it was computed (`verifiedAt`).
 */
export function chainVerificationQueryOptions() {
  return queryOptions({
    queryKey: chainVerificationKey,
    queryFn: ({ signal }) =>
      unwrap(auditApi.GET("/v1/audit-records:verify", { signal })),
    staleTime: Number.POSITIVE_INFINITY,
    refetchOnWindowFocus: false,
  });
}

/** What an export saved: the file's name and how many records it holds. */
export interface AuditTrailExport {
  fileName: string;
  recordCount: number;
}

/**
 * Exports a case's audit trail (`GET /v1/audit-records:export?caseId=`, `audit.export`) and saves it as a file. The
 * request goes through the API client like every other call (the session cookie and `X-CSRF: 1`, which the BFF requires
 * on `/api`, so a plain link could not download it); the CSV arrives as a `Blob`, named as the API's
 * `Content-Disposition` says (`audit-trail-<caseId>.csv`), and `fileSaver` hands it to the browser.
 */
export function exportAuditTrailMutationOptions() {
  return mutationOptions({
    mutationFn: async (caseId: string): Promise<AuditTrailExport> => {
      const { data, response } = await auditApi.GET(
        "/v1/audit-records:export",
        { params: { query: { caseId } }, parseAs: "blob" },
      );
      if (data === undefined) {
        throw new Error("The export returned no file.");
      }
      const fileName = fileNameFromDisposition(
        response.headers.get("Content-Disposition"),
        `audit-trail-${caseId}.csv`,
      );
      const text = await data.text();
      // RFC 4180 rows end with CRLF; quoted payloads keep their own line breaks escaped, so lines are rows.
      const rows = text.split(/\r?\n/).filter((line) => line !== "");
      fileSaver.save(
        new Blob([text], { type: "text/csv;charset=utf-8" }),
        fileName,
      );
      return { fileName, recordCount: Math.max(0, rows.length - 1) };
    },
  });
}
