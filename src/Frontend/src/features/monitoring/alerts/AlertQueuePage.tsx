import {
  keepPreviousData,
  useInfiniteQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { getRouteApi } from "@tanstack/react-router";
import { KeyboardIcon } from "lucide-react";
import { useState } from "react";
import {
  hasAlertFilters,
  noAlertFilters,
  toAlertListParams,
} from "@/features/monitoring/alerts/alert-queue-search";
import type { AlertQueueSearch } from "@/features/monitoring/alerts/alert-queue-search";
import { AlertFilters } from "@/features/monitoring/alerts/AlertFilters";
import {
  AlertQueueEmpty,
  AlertQueueFooter,
  BulkActionBar,
} from "@/features/monitoring/alerts/AlertQueueParts";
import { AlertTable } from "@/features/monitoring/alerts/AlertTable";
import { ResolveAlertDialog } from "@/features/monitoring/alerts/ResolveAlertDialog";
import { ShortcutsDialog } from "@/features/monitoring/alerts/ShortcutsDialog";
import { TriageNoticeAlert } from "@/features/monitoring/alerts/TriageNoticeAlert";
import { useAlertTriage } from "@/features/monitoring/alerts/use-alert-triage";
import {
  alertKeys,
  alertQueueQueryOptions,
} from "@/features/monitoring/api/alerts";
import type { AlertResponse } from "@/shared/api/generated/monitoring";
import { hasPermission } from "@/shared/auth/permissions";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

const route = getRouteApi("/alerts");

/** Moves the focus back to the queue's active row (after a dialog), if the queue has one. */
function focusActiveRow() {
  document
    .querySelector<HTMLElement>("tr[data-alert-id][data-active]")
    ?.focus();
}

/**
 * The alert queue (`/alerts`, #75): the Monitoring API's alerts in triage order (most severe first, then the oldest),
 * filtered by the address's search params (`alert-queue-search.ts`), for `alerts.read`.
 *
 * - **Triage** (`alerts.triage`): acknowledge, resolve with a note (a dialog), and acknowledge a selection in one batch
 *   with each alert's outcome reported. Every action sends the alert's `etag`; a `412` or `409` refreshes the queue and
 *   says so (`use-alert-triage.ts`). A read-only role (the operations manager) sees the same queue without them.
 * - **Keyboard**: the shortcuts of `queue-shortcuts.ts`, listed by `?` (`ShortcutsDialog`); see `AlertTable`.
 * - **SLA**: an Open Critical alert counts down to its escalation (`EscalationStatus`); when one crosses into it on
 *   screen, a polite announcement says so once and the queue is read again.
 * - **Freshness**: the queue refreshes on each live push (#81), and every 30 seconds without the live connection; "Load more" appends the next page of the cursor.
 */
export function AlertQueuePage() {
  const search = route.useSearch();
  const navigate = route.useNavigate();
  const canTriage = route.useRouteContext({
    select: ({ user }) => hasPermission(user, "alerts.triage"),
  });
  const queryClient = useQueryClient();
  const query = useInfiniteQuery({
    ...alertQueueQueryOptions(toAlertListParams(search)),
    placeholderData: keepPreviousData,
  });
  const alerts = query.data?.pages.flatMap((page) => page.items) ?? [];
  const triage = useAlertTriage();
  const [selection, setSelection] = useState<ReadonlySet<string>>(new Set());
  const selected = new Set(
    alerts.filter((alert) => selection.has(alert.id)).map((alert) => alert.id),
  );
  const [resolving, setResolving] = useState<AlertResponse>();
  const [resolveOpen, setResolveOpen] = useState(false);
  const [helpOpen, setHelpOpen] = useState(false);
  const [announcement, setAnnouncement] = useState("");

  function changeSearch(change: Partial<AlertQueueSearch>) {
    void navigate({ search: (previous) => ({ ...previous, ...change }) });
  }

  async function acknowledgeSelected() {
    await triage.acknowledgeMany(
      alerts.filter((alert) => selected.has(alert.id)),
    );
    setSelection(new Set());
  }

  return (
    <div className="mx-auto flex w-full max-w-6xl flex-col gap-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex flex-col gap-1">
          <h1 className="text-3xl font-semibold tracking-tight">Alerts</h1>
          <p className="text-muted-foreground">
            Alerts raised by the monitoring rules, most severe first, then the
            oldest. The filters are part of the address.
          </p>
        </div>
        <Button
          variant="outline"
          aria-keyshortcuts="?"
          onClick={() => {
            setHelpOpen(true);
          }}
        >
          <KeyboardIcon aria-hidden="true" />
          Keyboard shortcuts
        </Button>
      </header>

      <AlertFilters search={search} onSearchChange={changeSearch} />

      {canTriage && selected.size > 0 && (
        <BulkActionBar
          count={selected.size}
          running={[...selected].some((id) => triage.pending.has(id))}
          onAcknowledge={() => {
            void acknowledgeSelected();
          }}
          onClear={() => {
            setSelection(new Set());
          }}
        />
      )}
      {triage.notice !== undefined && (
        <TriageNoticeAlert
          notice={triage.notice}
          onDismiss={triage.dismissNotice}
        />
      )}

      {query.isPending ? (
        <LoadingSkeleton variant="table" rows={5} label="Loading alerts…" />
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
      ) : alerts.length === 0 ? (
        <AlertQueueEmpty
          filtered={hasAlertFilters(search)}
          onClearFilters={() => {
            changeSearch(noAlertFilters);
          }}
        />
      ) : (
        <div className="flex flex-col gap-4">
          <AlertTable
            alerts={alerts}
            canTriage={canTriage}
            selected={selected}
            onSelectedChange={setSelection}
            pending={triage.pending}
            busy={query.isPlaceholderData}
            onAcknowledge={(alert) => {
              void triage.acknowledge(alert);
            }}
            onResolve={(alert) => {
              setResolving(alert);
              setResolveOpen(true);
            }}
            onAcknowledgeSelected={() => {
              void acknowledgeSelected();
            }}
            onOpenCase={(alert) => {
              void navigate({
                to: "/cases/$caseId",
                params: { caseId: alert.caseId },
              });
            }}
            onShowShortcuts={() => {
              setHelpOpen(true);
            }}
            onEscalationDue={(alert) => {
              setAnnouncement(
                `Escalation due: ${alert.title}. Nobody acknowledged this critical alert in time.`,
              );
              void queryClient.invalidateQueries({ queryKey: alertKeys.all });
            }}
            onReachEnd={() => {
              if (query.hasNextPage && !query.isFetchingNextPage) {
                void query.fetchNextPage();
              }
            }}
          />
          <AlertQueueFooter
            count={alerts.length}
            hasMore={query.hasNextPage}
            loading={query.isFetchingNextPage}
            onLoadMore={() => {
              void query.fetchNextPage();
            }}
          />
          {query.isFetchNextPageError && (
            <ProblemDetailsAlert problem={toProblemDetails(query.error)} />
          )}
        </div>
      )}

      {/* The one announcement of the countdowns: a Critical alert crossing into escalation. */}
      <p role="status" aria-live="polite" className="sr-only">
        {announcement}
      </p>
      <ResolveAlertDialog
        alert={resolving}
        open={resolveOpen}
        onOpenChange={setResolveOpen}
        onCloseAutoFocus={(event) => {
          event.preventDefault();
          focusActiveRow();
        }}
        onResolve={async (note) => {
          if (resolving !== undefined) {
            await triage.resolve(resolving, note);
          }
          setResolveOpen(false);
        }}
      />
      <ShortcutsDialog
        open={helpOpen}
        onOpenChange={setHelpOpen}
        canTriage={canTriage}
      />
    </div>
  );
}
