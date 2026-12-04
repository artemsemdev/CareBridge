import { Link } from "@tanstack/react-router";
import type { AuditSearch } from "@/features/audit/explorer/audit-search";
import { shortEventType } from "@/features/audit/explorer/audit-event-types";
import { formatInstant, shortId } from "@/features/audit/explorer/format";
import type { AuditRecordSummary } from "@/shared/api/generated/audit";
import {
  Table,
  TableBody,
  TableCaption,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/shared/ui/table";

interface AuditRecordTableProps {
  /** The address's search params, which the links to the records keep. */
  search: AuditSearch;
  records: readonly AuditRecordSummary[];
}

/** An id in a cell: its start, with the whole id as the tooltip; the detail sheet shows it in full. */
function IdCell({ id, none }: { id: string | null; none: string }) {
  if (id === null) {
    return <span className="text-muted-foreground">{none}</span>;
  }
  return (
    <span title={id} className="font-mono text-xs">
      {shortId(id)}
    </span>
  );
}

/**
 * The audit records, newest first (#88): when, which event and from which context, what it is about, its case and the
 * user who acted, and its place in the chain. Each event name opens the record's detail sheet (`?record=<id>`), a link,
 * so it also opens in a new tab.
 */
export function AuditRecordTable({ search, records }: AuditRecordTableProps) {
  return (
    <Table>
      <TableCaption className="sr-only">
        Audit records, newest first
      </TableCaption>
      <TableHeader>
        <TableRow>
          <TableHead scope="col">Occurred</TableHead>
          <TableHead scope="col">Event</TableHead>
          <TableHead scope="col">Subject</TableHead>
          <TableHead scope="col">Case</TableHead>
          <TableHead scope="col">Actor</TableHead>
          <TableHead scope="col" className="text-right">
            Sequence
          </TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {records.map((record) => (
          <TableRow key={record.id} data-audit-record={record.id}>
            <TableCell className="text-xs whitespace-nowrap tabular-nums">
              <time dateTime={record.occurredAt}>
                {formatInstant(record.occurredAt)}
              </time>
            </TableCell>
            <TableCell>
              <div className="flex flex-col">
                <Link
                  to="/audit"
                  search={{ ...search, record: record.id }}
                  aria-label={`${shortEventType(record.eventType)}, record ${String(record.sequence)}`}
                  className="font-medium underline-offset-4 hover:underline focus-visible:underline"
                >
                  {shortEventType(record.eventType)}
                </Link>
                <span className="text-xs text-muted-foreground">
                  {record.source}
                </span>
              </div>
            </TableCell>
            <TableCell>
              <div className="flex flex-col">
                <span>{record.subjectType}</span>
                <IdCell id={record.subjectId} none="None" />
              </div>
            </TableCell>
            <TableCell>
              <IdCell id={record.caseId} none="None" />
            </TableCell>
            <TableCell>
              <IdCell id={record.actorId} none="System" />
            </TableCell>
            <TableCell className="text-right tabular-nums">
              #{String(record.sequence)}
            </TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
