import { ArchiveIcon } from "lucide-react";
import { caseStatusLabels } from "@/features/care-management/cases/case-list-search";
import type { CaseStatus } from "@/shared/api/generated/care-management";
import { Badge } from "@/shared/ui/badge";
import { StatusBadge } from "@/shared/ui/status-badge";
import type { StatusTone } from "@/shared/ui/status-badge";

const tones: Record<Exclude<CaseStatus, "closed">, StatusTone> = {
  open: "info",
  active: "success",
  onHold: "medium",
  readmitted: "high",
};

/**
 * A case's status as a badge with its label ("On hold"): a status tone with its icon, so the status never depends on
 * color alone. A closed case is no longer followed up, so it gets a neutral outline badge.
 */
export function CaseStatusBadge({ status }: { status: CaseStatus }) {
  const label = caseStatusLabels[status];
  if (status === "closed") {
    return (
      <Badge variant="outline">
        <ArchiveIcon aria-hidden="true" />
        {label}
      </Badge>
    );
  }
  return <StatusBadge tone={tones[status]}>{label}</StatusBadge>;
}
