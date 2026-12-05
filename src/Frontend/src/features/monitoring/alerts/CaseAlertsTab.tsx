import { Link } from "@tanstack/react-router";
import type { ReactNode } from "react";

export interface CaseAlertsTabProps {
  caseId: string;
  /**
   * The case's alerts: `CaseAlertsPanel` on the case page (the same card as the Observations tab's side column), a
   * `CaseAlertsCard` with fixed alerts in the stories.
   */
  alerts: ReactNode;
}

/**
 * The Alerts tab of a case (#305), for `alerts.read`: the case's open and acknowledged alerts (severity, raised time,
 * status and escalation countdown, refreshed by the live updates), then where to act on them. Triage happens in the
 * alert queue: "View in alert queue" opens it filtered to the case, and the case's resolved alerts are one more link
 * away (`/alerts?caseId=&status=resolved`).
 */
export function CaseAlertsTab({ caseId, alerts }: CaseAlertsTabProps) {
  return (
    <div className="flex max-w-3xl flex-col gap-4">
      {alerts}
      <p className="text-sm text-muted-foreground">
        Acknowledge and resolve these alerts in the alert queue. The case&apos;s
        earlier alerts are there too:{" "}
        <Link
          to="/alerts"
          search={{ caseId, status: "resolved" }}
          className="font-medium text-primary underline-offset-4 hover:underline focus-visible:underline"
        >
          resolved alerts of this case
        </Link>
        .
      </p>
    </div>
  );
}
