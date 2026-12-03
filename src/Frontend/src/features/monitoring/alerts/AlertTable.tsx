import { useTable } from "@tanstack/react-table";
import { cn } from "cn";
import { useEffect, useRef, useState } from "react";
import {
  alertTableFeatures,
  readOnlyAlertColumns,
  triageAlertColumns,
} from "@/features/monitoring/alerts/alert-columns";
import { AlertRowContext } from "@/features/monitoring/alerts/alert-row-context";
import type { AlertRowContextValue } from "@/features/monitoring/alerts/alert-row-context";
import { runQueueShortcut } from "@/features/monitoring/alerts/queue-keyboard";
import { SelectAllCheckbox } from "@/features/monitoring/alerts/SelectAllCheckbox";
import { useQueueShortcuts } from "@/features/monitoring/alerts/use-queue-shortcuts";
import type { AlertResponse } from "@/shared/api/generated/monitoring";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

export interface AlertTableProps {
  /** The alerts, in the API's triage order. */
  alerts: readonly AlertResponse[];
  /** The user may triage (`alerts.triage`): selection, actions and their shortcuts. */
  canTriage: boolean;
  selected: ReadonlySet<string>;
  onSelectedChange: (selected: ReadonlySet<string>) => void;
  /** The alerts with an action running. */
  pending?: ReadonlySet<string>;
  onAcknowledge: (alert: AlertResponse) => void;
  onResolve: (alert: AlertResponse) => void;
  onAcknowledgeSelected: () => void;
  onOpenCase: (alert: AlertResponse) => void;
  onShowShortcuts: () => void;
  /** An Open Critical alert's countdown reached its due time on screen. */
  onEscalationDue?: (alert: AlertResponse) => void;
  /** `j` on the last row: the page loads the next page, if there is one. */
  onReachEnd?: () => void;
  /** The rows are being replaced (new filters): the table is marked busy. */
  busy?: boolean;
}

const noPending: ReadonlySet<string> = new Set();

/** The row the focus is on: the remembered one, or the one now at its place (it was resolved or filtered out). */
function activeAlert(
  alerts: readonly AlertResponse[],
  cursor: { id: string; index: number } | undefined,
): AlertResponse | undefined {
  return (
    alerts.find((alert) => alert.id === cursor?.id) ??
    alerts[Math.min(cursor?.index ?? 0, alerts.length - 1)]
  );
}

/**
 * The triage queue as a table (TanStack Table), in the API's order. Keyboard (`queue-shortcuts.ts`,
 * `queue-keyboard.ts`): the rows have a roving focus, one row in the Tab order at a time (with its controls), moved
 * with j/k or the arrow keys; x or Space selects, a acknowledges, r resolves, Enter opens the case, Shift+A
 * acknowledges the selection and ? shows the shortcuts. A focused row reads as its cells (severity, title, status,
 * countdown); its checkbox, link and buttons carry the alert's title. When the focused row leaves the queue (resolved,
 * or filtered out), the focus moves to the row that takes its place.
 */
export function AlertTable(props: AlertTableProps) {
  const { alerts, canTriage, selected, onSelectedChange } = props;
  const body = useRef<HTMLTableSectionElement>(null);
  const hadFocus = useRef(false);
  const [cursor, setCursor] = useState<{ id: string; index: number }>();
  const active = activeAlert(alerts, cursor);
  const table = useTable({
    features: alertTableFeatures,
    columns: canTriage ? triageAlertColumns : readOnlyAlertColumns,
    data: [...alerts],
    getRowId: (row) => row.id,
  });

  function rowOf(id: string): HTMLElement | null {
    return (
      body.current?.querySelector<HTMLElement>(`tr[data-alert-id="${id}"]`) ??
      null
    );
  }

  function toggle(id: string) {
    const next = new Set(selected);
    if (!next.delete(id)) {
      next.add(id);
    }
    onSelectedChange(next);
  }

  useQueueShortcuts((shortcut, context) =>
    runQueueShortcut(
      {
        ...props,
        active,
        selectionSize: selected.size,
        toggle,
        clearSelection: () => {
          onSelectedChange(new Set());
        },
        focusAt: (index) => {
          const alert = alerts[Math.max(0, Math.min(index, alerts.length - 1))];
          if (alert !== undefined) {
            setCursor({ id: alert.id, index: alerts.indexOf(alert) });
            rowOf(alert.id)?.focus();
          }
        },
      },
      shortcut,
      context,
    ),
  );

  // The focused row left the queue (resolved, or filtered out after a change): focus the row now at its place.
  useEffect(() => {
    const focused = document.activeElement;
    if (
      hadFocus.current &&
      (focused === null || focused === document.body) &&
      active !== undefined
    ) {
      rowOf(active.id)?.focus();
    }
  });

  const context: AlertRowContextValue = {
    canTriage,
    selected,
    toggle,
    pending: props.pending ?? noPending,
    activeId: active?.id,
    onAcknowledge: props.onAcknowledge,
    onResolve: props.onResolve,
    onEscalationDue: props.onEscalationDue,
  };

  return (
    <AlertRowContext value={context}>
      <Table aria-busy={props.busy === true || undefined}>
        <TableCaption className="sr-only">
          Alerts, most severe first, then oldest first. Press question mark for
          the keyboard shortcuts.
        </TableCaption>
        <TableHeader>
          {table.getHeaderGroups().map((group) => (
            <TableRow key={group.id}>
              {group.headers.map((header) => (
                <TableHead key={header.id} scope="col">
                  {header.column.id === "select" ? (
                    <SelectAllCheckbox
                      alerts={alerts}
                      selected={selected}
                      onSelectedChange={onSelectedChange}
                    />
                  ) : header.column.id === "actions" ? (
                    <span className="sr-only">Actions</span>
                  ) : (
                    <table.FlexRender header={header} />
                  )}
                </TableHead>
              ))}
            </TableRow>
          ))}
        </TableHeader>
        <TableBody
          ref={body}
          onFocus={() => {
            hadFocus.current = true;
          }}
          onBlur={(event) => {
            hadFocus.current =
              event.relatedTarget !== null &&
              body.current?.contains(event.relatedTarget) === true;
          }}
        >
          {table.getRowModel().rows.map((row, index) => {
            const alert = row.original;
            const isActive = alert.id === active?.id;
            return (
              <TableRow
                key={row.id}
                data-alert-id={alert.id}
                data-active={isActive || undefined}
                data-state={selected.has(alert.id) ? "selected" : undefined}
                data-severity={alert.severity}
                tabIndex={isActive ? 0 : -1}
                className={cn(
                  "outline-none focus-visible:bg-accent/60 focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-inset",
                  alert.status === "resolved" && "text-muted-foreground",
                )}
                onFocus={() => {
                  if (!isActive) {
                    setCursor({ id: alert.id, index });
                  }
                }}
              >
                {row.getAllCells().map((cell) => (
                  <TableCell key={cell.id} className="align-top">
                    <table.FlexRender cell={cell} />
                  </TableCell>
                ))}
              </TableRow>
            );
          })}
        </TableBody>
      </Table>
    </AlertRowContext>
  );
}
