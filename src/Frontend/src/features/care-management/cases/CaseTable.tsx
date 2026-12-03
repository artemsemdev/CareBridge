import { Link } from "@tanstack/react-router";
import {
  createColumnHelper,
  tableFeatures,
  useTable,
} from "@tanstack/react-table";
import { CaseStatusBadge } from "@/features/care-management/components/CaseStatusBadge";
import { formatCalendarDate } from "@/features/care-management/components/format";
import type { CaseListItem } from "@/shared/api/generated/care-management";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

// TanStack Table 9: no optional features. The API filters, sorts and pages the caseload (server-side), so the table
// only lays out the rows it is given; the columns and features live at module scope, as the library requires.
const features = tableFeatures({});
const column = createColumnHelper<typeof features, CaseListItem>();

const columns = column.columns([
  column.accessor("patientRef", {
    header: "Patient",
    cell: ({ row }) => (
      <Link
        to="/cases/$caseId"
        params={{ caseId: row.original.id }}
        className="font-medium text-primary underline-offset-4 hover:underline focus-visible:underline"
      >
        {row.original.patientRef}
      </Link>
    ),
  }),
  column.accessor("primaryDiagnosis", {
    header: "Diagnosis",
    cell: ({ getValue }) => <span className="font-mono">{getValue()}</span>,
  }),
  column.accessor("dischargeDate", {
    header: "Discharged",
    cell: ({ getValue }) => (
      <time dateTime={getValue()}>{formatCalendarDate(getValue())}</time>
    ),
  }),
  column.accessor("status", {
    header: "Status",
    cell: ({ getValue }) => <CaseStatusBadge status={getValue()} />,
  }),
]);

/** The column the API sorts by (newest discharge first, `GET /v1/cases`): announced with `aria-sort`. */
const sortedColumn = "dischargeDate";

interface CaseTableProps {
  cases: CaseListItem[];
  /** True while the rows are being replaced (new filters): marks the table busy for assistive technology. */
  busy?: boolean;
}

/**
 * The caseload as a table: one row per case, newest discharge first. The patient reference links to the case, so
 * every row has one focusable element and the table reads as a table (caption, column headers with `scope`, the sort
 * order as `aria-sort`).
 */
export function CaseTable({ cases, busy = false }: CaseTableProps) {
  const table = useTable({
    features,
    columns,
    data: cases,
    getRowId: (row) => row.id,
  });

  return (
    <Table aria-busy={busy || undefined}>
      <TableCaption className="sr-only">
        Cases, newest discharge first
      </TableCaption>
      <TableHeader>
        {table.getHeaderGroups().map((group) => (
          <TableRow key={group.id}>
            {group.headers.map((header) => (
              <TableHead
                key={header.id}
                scope="col"
                aria-sort={
                  header.column.id === sortedColumn ? "descending" : undefined
                }
              >
                <table.FlexRender header={header} />
              </TableHead>
            ))}
          </TableRow>
        ))}
      </TableHeader>
      <TableBody>
        {table.getRowModel().rows.map((row) => (
          <TableRow key={row.id}>
            {row.getAllCells().map((cell) => (
              <TableCell key={cell.id}>
                <table.FlexRender cell={cell} />
              </TableCell>
            ))}
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
