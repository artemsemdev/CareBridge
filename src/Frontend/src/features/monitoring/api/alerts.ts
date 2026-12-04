import {
  infiniteQueryOptions,
  mutationOptions,
  queryOptions,
} from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import {
  createQueryKeys,
  isApiError,
  unwrap,
  unwrapVersioned,
} from "@/shared/api";
import { monitoringApi } from "@/shared/api/generated/monitoring";
import { liveRefetchInterval } from "@/shared/live";
import type {
  AlertStatus,
  AlertType,
  BatchAcknowledgeAlertItem,
  Severity,
} from "@/shared/api/generated/monitoring";

/** The query of an alert list as the API takes it (`GET /v1/alerts`), and as its query key holds it. */
export interface AlertListParams {
  status?: AlertStatus[];
  severity?: Severity[];
  type?: AlertType[];
  caseId?: string;
  escalated?: boolean;
}

/**
 * The query keys of the alerts: `["monitoring", "alerts", ...]`. The queue's pages are `list(params)`, a case's panel
 * `forCase(caseId)` (one page, not the queue's infinite pages, so it needs a key of its own even for the same query),
 * the counters `summary(caseId)`; a triage action invalidates `all`, which covers them all.
 */
export const alertKeys = {
  ...createQueryKeys<AlertListParams>("monitoring", "alerts"),
  forCase: (caseId: string) =>
    ["monitoring", "alerts", "case", caseId] as const,
  summary: (caseId?: string) =>
    ["monitoring", "alerts", "summary", caseId ?? "all"] as const,
};

/** Rows per page of the queue. The API allows 1 to 100 and defaults to 25. */
export const alertPageSize = 25;

/**
 * How often the queue and the counters refresh themselves without a live connection: new alerts arrive without a user
 * action. With the live connection up (#81), pushes refresh them and they poll every 5 minutes as a safety net
 * (`liveRefetchInterval`).
 */
export const alertRefreshInterval = 30_000;

/** The unresolved statuses: the queue's default view and the alerts a case shows. */
export const unresolvedStatuses = [
  "open",
  "acknowledged",
] as const satisfies readonly AlertStatus[];

/**
 * The triage queue, one page per API call (`GET /v1/alerts`): the API sorts it in triage order (severity descending,
 * then the oldest first) and pages it with a keyset cursor, so "Load more" appends the next page. The list refreshes
 * every 30 seconds while it is shown, all loaded pages at once, or on each push when the live connection is up.
 */
export function alertQueueQueryOptions(params: AlertListParams) {
  return infiniteQueryOptions({
    queryKey: alertKeys.list(params),
    queryFn: ({ pageParam, signal }) =>
      unwrap(
        monitoringApi.GET("/v1/alerts", {
          params: {
            query: {
              ...params,
              pageSize: alertPageSize,
              ...(pageParam === undefined ? {} : { cursor: pageParam }),
            },
          },
          signal,
        }),
      ),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (lastPage) =>
      lastPage.hasMore && lastPage.nextCursor !== null
        ? lastPage.nextCursor
        : undefined,
    refetchInterval: liveRefetchInterval(alertRefreshInterval),
  });
}

/** The most alerts a case's panel shows: the first page of 50, in triage order. */
export const caseAlertsLimit = 50;

/** The unresolved alerts of one case, in triage order (`GET /v1/alerts?caseId=&status=open&status=acknowledged`). */
export function caseAlertsQueryOptions(caseId: string) {
  return queryOptions({
    queryKey: alertKeys.forCase(caseId),
    queryFn: ({ signal }) =>
      unwrap(
        monitoringApi.GET("/v1/alerts", {
          params: {
            query: {
              caseId,
              status: [...unresolvedStatuses],
              pageSize: caseAlertsLimit,
            },
          },
          signal,
        }),
      ),
  });
}

/**
 * The queue's counters (`GET /v1/alerts:summarize`): open and acknowledged alerts by severity, and the escalated ones.
 * The sidebar shows them, so they refresh every 30 seconds and when the window regains focus.
 */
export function alertSummaryQueryOptions() {
  return queryOptions({
    queryKey: alertKeys.summary(),
    queryFn: ({ signal }) =>
      unwrap(monitoringApi.GET("/v1/alerts:summarize", { signal })),
    staleTime: 10_000,
    refetchInterval: liveRefetchInterval(alertRefreshInterval),
    refetchOnWindowFocus: true,
  });
}

/**
 * Marks every alert query stale and refetches the ones on screen: the queue, the counters and the case panels. For
 * other features and the live updates hook (#81), which must not reach into `alertKeys`.
 */
export function invalidateAlerts(queryClient: QueryClient): Promise<void> {
  return queryClient.invalidateQueries({ queryKey: alertKeys.all });
}

/** `true` for the API's `412`: the alert changed since it was read, so the action was not taken. */
export function isStaleAlertError(error: unknown): boolean {
  return isApiError(error) && error.status === 412;
}

/** An action on one alert, over its version as the user saw it (the list item's `etag`). */
export interface AlertChange {
  id: string;
  etag: string;
}

export interface ResolveAlertVariables extends AlertChange {
  /** What was done about the alert: 1 to 1000 characters, trimmed. */
  note: string;
}

function alertPath({ id, etag }: AlertChange) {
  return { path: { id }, header: { "If-Match": etag } };
}

/**
 * What a triage action does to the cache: whatever happened (done, `412` stale, `409` handled elsewhere), every alert
 * list and counter is refetched, and the action stays pending until then, so the row the user sees is the current one.
 */
function refreshAlerts(queryClient: QueryClient) {
  return {
    onSettled: () => queryClient.invalidateQueries({ queryKey: alertKeys.all }),
  };
}

/** Acknowledges an open alert (`POST /v1/alerts/{id}:acknowledge`, `alerts.triage`, `If-Match`). */
export function acknowledgeAlertMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...alertKeys.all, "acknowledge"],
    mutationFn: (change: AlertChange) =>
      unwrapVersioned(
        monitoringApi.POST("/v1/alerts/{id}:acknowledge", {
          params: alertPath(change),
        }),
      ),
    ...refreshAlerts(queryClient),
  });
}

/** Resolves an open or acknowledged alert with a note (`POST /v1/alerts/{id}:resolve`, `If-Match`). */
export function resolveAlertMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...alertKeys.all, "resolve"],
    mutationFn: ({ note, ...change }: ResolveAlertVariables) =>
      unwrapVersioned(
        monitoringApi.POST("/v1/alerts/{id}:resolve", {
          params: alertPath(change),
          body: { note },
        }),
      ),
    ...refreshAlerts(queryClient),
  });
}

/**
 * Acknowledges up to 100 alerts at once (`POST /v1/alerts:batchAcknowledge`), each with the etag it was read with. The
 * API is not atomic and always answers `200` with one outcome per item, which the screen reports.
 */
export function batchAcknowledgeMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...alertKeys.all, "batchAcknowledge"],
    mutationFn: async (items: BatchAcknowledgeAlertItem[]) => {
      const response = await unwrap(
        monitoringApi.POST("/v1/alerts:batchAcknowledge", { body: { items } }),
      );
      return response.results;
    },
    ...refreshAlerts(queryClient),
  });
}

/** The most alerts one batch acknowledges (the API's limit). */
export const maxBatchSize = 100;
