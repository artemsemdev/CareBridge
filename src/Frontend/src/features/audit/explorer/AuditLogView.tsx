import { useId } from "react";
import { AuditFilters } from "@/features/audit/explorer/AuditFilters";
import { AuditRecords } from "@/features/audit/explorer/AuditRecords";
import type { AuditRecordsState } from "@/features/audit/explorer/AuditRecords";
import {
  hasAuditFilters,
  noAuditFilters,
} from "@/features/audit/explorer/audit-search";
import type { AuditSearch } from "@/features/audit/explorer/audit-search";
import { ChainStatusCard } from "@/features/audit/explorer/ChainStatusCard";
import type { ChainVerificationState } from "@/features/audit/explorer/chain-status";
import { ExportTrail } from "@/features/audit/explorer/ExportTrail";
import type { TrailExport } from "@/features/audit/explorer/use-trail-export";

/** The chain's status for a user with `audit.verify`. */
export interface ChainCheck {
  verification: ChainVerificationState;
  verifying: boolean;
  verify: () => void;
}

export interface AuditLogViewProps {
  /** The address's search params: the filters. */
  search: AuditSearch;
  /** Changes some search params; the page merges them into the address. */
  onSearchChange: (change: Partial<AuditSearch>) => void;
  records: AuditRecordsState;
  /** The chain's status, for `audit.verify`; without it there is no chain card. */
  chain?: ChainCheck | undefined;
  /** The export of a case's trail, for `audit.export`; without it there is no export. */
  trailExport?: TrailExport | undefined;
}

/**
 * The audit explorer (`/audit`, #88): the hash chain's status for the auditor, the filters, the export of a case's
 * trail and the records, newest first. What each part shows depends on the permissions the page passes: the operations
 * manager (`audit.read`) reads the log; only the auditor (`audit.verify`, `audit.export`) also verifies and exports it.
 */
export function AuditLogView({
  search,
  onSearchChange,
  records,
  chain,
  trailExport,
}: AuditLogViewProps) {
  const recordsHeadingId = useId();
  const filterKey = JSON.stringify([
    search.caseId,
    search.actorId,
    search.eventType,
    search.from,
    search.to,
  ]);
  return (
    <div className="mx-auto flex w-full max-w-6xl flex-col gap-6">
      <header className="flex flex-col gap-1">
        <h1 className="text-3xl font-semibold tracking-tight">Audit log</h1>
        <p className="text-muted-foreground">
          Every event the contexts published and every read of a case, in a
          tamper-evident, append-only log. Times are UTC.
        </p>
      </header>
      {chain !== undefined && (
        <ChainStatusCard
          verification={chain.verification}
          verifying={chain.verifying}
          onVerify={chain.verify}
        />
      )}
      <section
        aria-labelledby={recordsHeadingId}
        className="flex flex-col gap-4"
      >
        <h2 id={recordsHeadingId} className="text-lg font-semibold">
          Records
        </h2>
        <AuditFilters
          key={filterKey}
          search={search}
          onApply={onSearchChange}
        />
        {trailExport !== undefined && (
          <ExportTrail caseId={search.caseId} trailExport={trailExport} />
        )}
        <AuditRecords
          search={search}
          records={records}
          filtered={hasAuditFilters(search)}
          onClearFilters={() => {
            onSearchChange(noAuditFilters);
          }}
        />
      </section>
    </div>
  );
}
