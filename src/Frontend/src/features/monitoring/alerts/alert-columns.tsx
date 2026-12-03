import { createColumnHelper, tableFeatures } from "@tanstack/react-table";
import {
  ActionsCell,
  AlertCell,
  CaseCell,
  SelectCell,
  StatusCell,
} from "@/features/monitoring/alerts/AlertCells";
import { AlertSeverityBadge } from "@/features/monitoring/components/AlertSeverityBadge";
import { formatReadingTime } from "@/features/monitoring/components/format";
import type { AlertResponse } from "@/shared/api/generated/monitoring";

// TanStack Table 9 without optional features: the API filters, sorts and pages the queue, so the table lays out the
// rows it is given. Selection and the roving focus are the queue's own state (AlertTable), which the cells read from
// AlertRowContext. The columns live at module scope, as the library requires.
export const alertTableFeatures = tableFeatures({});
const column = createColumnHelper<typeof alertTableFeatures, AlertResponse>();

const readColumns = [
  column.accessor("severity", {
    header: "Severity",
    cell: ({ getValue }) => <AlertSeverityBadge severity={getValue()} />,
  }),
  column.accessor("title", {
    header: "Alert",
    cell: ({ row }) => <AlertCell alert={row.original} />,
  }),
  column.accessor("status", {
    header: "Status",
    cell: ({ row }) => <StatusCell alert={row.original} />,
  }),
  column.accessor("raisedAt", {
    header: "Raised",
    cell: ({ getValue }) => (
      <time dateTime={getValue()} className="whitespace-nowrap">
        {formatReadingTime(getValue())}
      </time>
    ),
  }),
  column.display({
    id: "case",
    header: "Case",
    cell: ({ row }) => <CaseCell alert={row.original} />,
  }),
];

/** The columns for a user who may only read the queue. */
export const readOnlyAlertColumns = column.columns(readColumns);

/** The columns for a user who triages: a selection checkbox first and the actions last. */
export const triageAlertColumns = column.columns([
  column.display({
    id: "select",
    header: "Select",
    cell: ({ row }) => <SelectCell alert={row.original} />,
  }),
  ...readColumns,
  column.display({
    id: "actions",
    header: "Actions",
    cell: ({ row }) => <ActionsCell alert={row.original} />,
  }),
]);
