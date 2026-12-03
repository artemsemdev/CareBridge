import {
  createColumnHelper,
  tableFeatures,
  useTable,
} from "@tanstack/react-table";
import { formatReadingTime } from "@/features/monitoring/components/format";
import { formatValue } from "@/features/monitoring/components/grading";
import type { GradedReading } from "@/features/monitoring/components/grading";
import { ReadingGradeLabel } from "@/features/monitoring/components/ReadingGradeLabel";
import { ReadingMarkIcon } from "@/features/monitoring/components/ReadingMark";
import type { ObservationSource } from "@/shared/api/generated/monitoring";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

// TanStack Table 9 without optional features: the readings come sorted from the API (newest first) and the table
// only lays them out. The columns and features live at module scope, as the library requires.
const features = tableFeatures({});
/** A row: a graded reading, and whether its type has bands (see `ReadingGradeLabel`). */
type ReadingRow = GradedReading & { hasBands: boolean };

const column = createColumnHelper<typeof features, ReadingRow>();

const sourceLabels: Record<ObservationSource, string> = {
  manual: "Entered by hand",
  device: "Device",
};

const columns = column.columns([
  column.accessor((row) => row.reading.effectiveAt, {
    id: "effectiveAt",
    header: "Taken (UTC)",
    cell: ({ getValue }) => (
      <time dateTime={getValue()}>{formatReadingTime(getValue())}</time>
    ),
  }),
  column.accessor("value", {
    header: "Value",
    cell: ({ row }) => (
      <span className="inline-flex items-center gap-2 font-medium tabular-nums">
        <ReadingMarkIcon severity={row.original.grade?.severity ?? null} />
        {formatValue(row.original.value)} {row.original.reading.unit}
      </span>
    ),
  }),
  column.accessor("grade", {
    header: "Status",
    cell: ({ row }) => (
      <ReadingGradeLabel
        grade={row.original.grade}
        graded={row.original.hasBands}
      />
    ),
  }),
  column.accessor((row) => row.reading.source, {
    id: "source",
    header: "Source",
    cell: ({ getValue }) => sourceLabels[getValue()],
  }),
]);

interface ReadingsTableProps {
  id?: string;
  /** The type's name, for the caption: "Heart rate readings, newest first". */
  display: string;
  /** The readings with their grades, newest first. */
  graded: GradedReading[];
  /** The type has threshold bands (see `ReadingGradeLabel`). */
  hasBands: boolean;
}

/**
 * The readings of a chart as a table, the chart's accessible alternative: one row per reading, newest first, with its
 * time, value and unit (with the chart's mark of its severity), its grade in words (severity badge and band) and its
 * source.
 */
export function ReadingsTable({
  id,
  display,
  graded,
  hasBands,
}: ReadingsTableProps) {
  const table = useTable({
    features,
    columns,
    data: graded.map((item) => ({ ...item, hasBands })),
    getRowId: (row) => row.reading.id,
  });

  return (
    <Table id={id}>
      <TableCaption className="sr-only">
        {display} readings, newest first
      </TableCaption>
      <TableHeader>
        {table.getHeaderGroups().map((group) => (
          <TableRow key={group.id}>
            {group.headers.map((header) => (
              <TableHead key={header.id} scope="col">
                <table.FlexRender header={header} />
              </TableHead>
            ))}
          </TableRow>
        ))}
      </TableHeader>
      <TableBody>
        {table.getRowModel().rows.map((row) => (
          <TableRow
            key={row.id}
            data-severity={row.original.grade?.severity ?? "normal"}
          >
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
