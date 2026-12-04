import { FilterIcon } from "lucide-react";
import { useId } from "react";
import type { ReactNode } from "react";
import { formatInstant } from "@/features/audit/explorer/format";
import type { AuditRecordResponse } from "@/shared/api/generated/audit";
import { Button } from "@/shared/ui/button";

interface AuditRecordDetailsProps {
  record: AuditRecordResponse;
  /** Shows the records of the record's case in the list (and closes the sheet); none when it has no case. */
  onShowCase?: (caseId: string) => void;
}

function Field({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-0.5">
      <dt className="text-xs text-muted-foreground">{term}</dt>
      <dd className="text-sm break-all">{children}</dd>
    </div>
  );
}

function Id({ value, none }: { value: string | null; none: string }) {
  return value === null ? (
    <span className="text-muted-foreground">{none}</span>
  ) : (
    <code className="font-mono text-xs">{value}</code>
  );
}

/**
 * One audit record in full (#88): the event, its subject, case, actor and trace, the event's payload as it was
 * recorded, and its link in the hash chain (the previous record's hash and its own), so an auditor can check a link
 * by hand (audit-log.md §3). The payload carries ids and codes only: the events are PHI-minimized by contract.
 */
export function AuditRecordDetails({
  record,
  onShowCase,
}: AuditRecordDetailsProps) {
  const caseId = record.caseId;
  const id = useId();
  return (
    <div className="flex flex-col gap-6">
      <section aria-label="Event" className="flex flex-col gap-3">
        <dl className="grid gap-3 sm:grid-cols-2">
          <Field term="Event type">
            <code className="font-mono text-xs">{record.eventType}</code>{" "}
            (version {String(record.eventVersion)})
          </Field>
          <Field term="Source">{record.source}</Field>
          <Field term="Occurred">{formatInstant(record.occurredAt)}</Field>
          <Field term="Recorded">{formatInstant(record.recordedAt)}</Field>
          <Field term="Subject">
            {record.subjectType} <Id value={record.subjectId} none="None" />
          </Field>
          <Field term="Case">
            <Id value={caseId} none="None" />
          </Field>
          <Field term="Actor (user ID)">
            <Id value={record.actorId} none="None: the event names no user" />
          </Field>
          <Field term="Trace ID">
            <Id value={record.traceId} none="None" />
          </Field>
          <Field term="Event ID">
            <Id value={record.eventId} none="None" />
          </Field>
          <Field term="Record ID">
            <Id value={record.id} none="None" />
          </Field>
        </dl>
        {caseId !== null && onShowCase !== undefined && (
          <Button
            variant="outline"
            size="sm"
            className="self-start"
            onClick={() => {
              onShowCase(caseId);
            }}
          >
            <FilterIcon aria-hidden="true" />
            Show this case's records
          </Button>
        )}
      </section>
      <section
        aria-labelledby={`${id}-payload`}
        className="flex flex-col gap-2"
      >
        <h3 id={`${id}-payload`} className="font-semibold">
          Payload
        </h3>
        <pre
          tabIndex={0}
          aria-labelledby={`${id}-payload`}
          className="max-h-72 overflow-auto rounded-lg border bg-muted p-3 font-mono text-xs outline-none focus-visible:ring-2 focus-visible:ring-ring"
        >
          {JSON.stringify(record.payload, null, 2)}
        </pre>
      </section>
      <section aria-labelledby={`${id}-chain`} className="flex flex-col gap-2">
        <h3 id={`${id}-chain`} className="font-semibold">
          Hash chain
        </h3>
        <dl className="grid gap-3">
          <Field term="Sequence">#{String(record.sequence)}</Field>
          <Field term="Hash version">{String(record.hashVersion)}</Field>
          <Field term="Previous hash">
            <code className="font-mono text-xs">{record.previousHash}</code>
          </Field>
          <Field term="Hash">
            <code className="font-mono text-xs">{record.hash}</code>
          </Field>
        </dl>
      </section>
    </div>
  );
}
