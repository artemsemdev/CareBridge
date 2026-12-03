import { Link } from "@tanstack/react-router";
import {
  createColumnHelper,
  tableFeatures,
  useTable,
} from "@tanstack/react-table";
import { ArrowDownIcon, ArrowUpIcon, ChevronsUpDownIcon } from "lucide-react";
import {
  defaultCaseSort,
  nextCaseSort,
  parseCaseSort,
} from "@/features/care-management/cases/case-list-search";
import type {
  CaseSort,
  CaseSortField,
} from "@/features/care-management/cases/case-list-search";
import { CaseStatusBadge } from "@/features/care-management/components/CaseStatusBadge";
import { formatCalendarDate } from "@/features/care-management/components/format";
import type { CaseListItem } from "@/shared/api/generated/care-management";
import { Button } from "@/shared/ui/button";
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
  column.accessor("openedAt", {
    header: "Opened",
    // The day the case was opened, in UTC like every date the list shows (the API sends UTC times).
    cell: ({ getValue }) => (
      <time dateTime={getValue()}>{formatCalendarDate(getValue())}</time>
    ),
  }),
  column.accessor("status", {
    header: "Status",
    cell: ({ getValue }) => <CaseStatusBadge status={getValue()} />,
  }),
]);

/** The columns the API can sort by: their ids are the fields of the `sort` values. */
const sortableColumns: ReadonlySet<string> = new Set<CaseSortField>([
  "dischargeDate",
  "openedAt",
  "status",
]);

/** How the caption reads each order, so the table's accessible name says how it is sorted. */
const sortCaptions: Record<CaseSort, string> = {
  "-dischargeDate": "Cases, newest discharge first",
  dischargeDate: "Cases, oldest discharge first",
  "-openedAt": "Cases, most recently opened first",
  openedAt: "Cases, earliest opened first",
  status: "Cases by status, open first",
  "-status": "Cases by status, closed first",
};

interface CaseTableProps {
  cases: CaseListItem[];
  /** The order the rows are in (the API sorted them): announced with `aria-sort` on its column. */
  sort?: CaseSort;
  /** Asks for another order: the column header buttons call it with the order they lead to. */
  onSortChange: (sort: CaseSort) => void;
  /** True while the rows are being replaced (new filters or sort): marks the table busy for assistive technology. */
  busy?: boolean;
}

/**
 * The caseload as a table: one row per case, in the order the API returned them. The patient reference links to the
 * case, so every row has one focusable element, and the table reads as a table (caption, column headers with `scope`).
 *
 * The discharge date, opened date and status headers are buttons that sort by their column (the WAI-ARIA sortable
 * table pattern): the sorted column has `aria-sort`, its button shows the direction, and activating it again reverses
 * the order. The caption names the order, so the table's accessible name changes with it.
 */
export function CaseTable({
  cases,
  sort = defaultCaseSort,
  onSortChange,
  busy = false,
}: CaseTableProps) {
  const table = useTable({
    features,
    columns,
    data: cases,
    getRowId: (row) => row.id,
  });
  const sorted = parseCaseSort(sort);

  return (
    <Table aria-busy={busy || undefined}>
      <TableCaption className="sr-only">{sortCaptions[sort]}</TableCaption>
      <TableHeader>
        {table.getHeaderGroups().map((group) => (
          <TableRow key={group.id}>
            {group.headers.map((header) => {
              const field = header.column.id;
              if (!sortableColumns.has(field)) {
                return (
                  <TableHead key={header.id} scope="col">
                    <table.FlexRender header={header} />
                  </TableHead>
                );
              }
              const direction =
                sorted.field === field ? sorted.direction : undefined;
              const SortIcon =
                direction === "ascending"
                  ? ArrowUpIcon
                  : direction === "descending"
                    ? ArrowDownIcon
                    : ChevronsUpDownIcon;
              return (
                <TableHead key={header.id} scope="col" aria-sort={direction}>
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    className="-ml-2.5 text-sm"
                    onClick={() => {
                      onSortChange(nextCaseSort(sort, field as CaseSortField));
                    }}
                  >
                    <table.FlexRender header={header} />
                    <SortIcon
                      aria-hidden="true"
                      data-icon="inline-end"
                      className={
                        direction === undefined
                          ? "text-muted-foreground"
                          : undefined
                      }
                    />
                  </Button>
                </TableHead>
              );
            })}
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
