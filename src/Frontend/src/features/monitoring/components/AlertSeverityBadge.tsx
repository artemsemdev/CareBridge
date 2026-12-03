import {
  severityLabels,
  severityTones,
} from "@/features/monitoring/components/grading";
import type { Severity } from "@/shared/api/generated/monitoring";
import { StatusBadge } from "@/shared/ui/status-badge";

/** An alert's severity as a badge: its colour, its own icon and its name, so it never depends on colour alone. */
export function AlertSeverityBadge({ severity }: { severity: Severity }) {
  return (
    <StatusBadge tone={severityTones[severity]}>
      {severityLabels[severity]}
    </StatusBadge>
  );
}
