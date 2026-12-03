import { CircleCheckIcon, CircleDotIcon, EyeIcon } from "lucide-react";
import { alertStatusLabels } from "@/features/monitoring/alerts/alert-queue-search";
import type { AlertStatus } from "@/shared/api/generated/monitoring";

const statusIcons = {
  open: CircleDotIcon,
  acknowledged: EyeIcon,
  resolved: CircleCheckIcon,
} satisfies Record<AlertStatus, unknown>;

/** Where triage of an alert stands, as an icon and a word: Open, Acknowledged or Resolved. */
export function AlertStatusLabel({ status }: { status: AlertStatus }) {
  const Icon = statusIcons[status];
  return (
    <span
      data-status={status}
      className="inline-flex items-center gap-1 text-sm whitespace-nowrap"
    >
      <Icon aria-hidden="true" className="size-3.5 text-muted-foreground" />
      {alertStatusLabels[status]}
    </span>
  );
}
