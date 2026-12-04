import { DownloadIcon } from "lucide-react";
import type { TrailExport } from "@/features/audit/explorer/use-trail-export";
import { Button } from "@/shared/ui/button";

interface ExportTrailProps {
  /** The case filter in the address: the case whose trail to export, or `undefined` when the list is not one case's. */
  caseId: string | undefined;
  trailExport: TrailExport;
}

/**
 * Exports a case's audit trail as CSV (#88), for `audit.export`: the acceptance criterion of #88. The API exports one
 * case, so the button is there once the list is filtered to a case; until then a line says how to get it.
 */
export function ExportTrail({ caseId, trailExport }: ExportTrailProps) {
  if (caseId === undefined) {
    return (
      <p className="text-sm text-muted-foreground">
        To export a case&apos;s audit trail as CSV, filter the log by its case
        ID.
      </p>
    );
  }
  return (
    <Button
      variant="outline"
      className="self-start"
      disabled={trailExport.pending}
      onClick={() => {
        trailExport.start(caseId);
      }}
    >
      <DownloadIcon aria-hidden="true" />
      {trailExport.pending
        ? "Exporting…"
        : "Export the case's audit trail (CSV)"}
    </Button>
  );
}
