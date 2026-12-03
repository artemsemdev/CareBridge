import { Link } from "@tanstack/react-router";
import { ArrowRightIcon } from "lucide-react";
import { useId } from "react";
import type { ReactNode } from "react";
import { AlertStatusLabel } from "@/features/monitoring/alerts/AlertStatusLabel";
import { EscalationStatus } from "@/features/monitoring/alerts/EscalationStatus";
import { AlertSeverityBadge } from "@/features/monitoring/components/AlertSeverityBadge";
import { formatReadingTime } from "@/features/monitoring/components/format";
import type { AlertResponse } from "@/shared/api/generated/monitoring";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/ui/card";

interface CaseAlertsCardProps {
  caseId: string;
  /** The case's unresolved alerts in triage order; `undefined` while they load or when they failed. */
  alerts: readonly AlertResponse[] | undefined;
  /** What shows instead of the list while it loads or after it failed. */
  placeholder?: ReactNode;
  /** The API has more alerts than the card shows. */
  hasMore?: boolean;
}

/**
 * The case's alerts as a card (`CaseAlertsPanel` reads them): each one's severity (badge with icon and word), title,
 * raised time, status when acknowledged, and escalation countdown, then a link to the queue filtered to the case. The
 * list is a polite live region for additions only, so an alert that a new reading raised is announced once, and
 * nothing else is.
 */
export function CaseAlertsCard({
  caseId,
  alerts,
  placeholder,
  hasMore = false,
}: CaseAlertsCardProps) {
  const headingId = useId();
  return (
    <section aria-labelledby={headingId}>
      <Card>
        <CardHeader>
          <CardTitle>
            <h2 id={headingId}>Alerts</h2>
          </CardTitle>
        </CardHeader>
        <CardContent className="flex flex-col gap-3">
          {placeholder}
          {alerts?.length === 0 && (
            <p className="text-sm text-muted-foreground">
              No open alerts for this case.
            </p>
          )}
          <ul
            aria-labelledby={headingId}
            aria-live="polite"
            aria-relevant="additions"
            className="flex flex-col gap-3 empty:hidden"
          >
            {alerts?.map((alert) => (
              <li
                key={alert.id}
                data-severity={alert.severity}
                className="flex flex-col gap-1 rounded-md border p-3"
              >
                <div className="flex flex-wrap items-center gap-2">
                  <AlertSeverityBadge severity={alert.severity} />
                  <span className="font-medium">{alert.title}</span>
                </div>
                <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm text-muted-foreground">
                  <span>
                    Raised{" "}
                    <time dateTime={alert.raisedAt}>
                      {formatReadingTime(alert.raisedAt)}
                    </time>
                  </span>
                  {alert.status !== "open" && (
                    <AlertStatusLabel status={alert.status} />
                  )}
                </div>
                <EscalationStatus alert={alert} />
              </li>
            ))}
          </ul>
          {hasMore && (
            <p className="text-sm text-muted-foreground">
              More alerts are in the queue.
            </p>
          )}
          <Link
            to="/alerts"
            search={{ caseId }}
            className="inline-flex items-center gap-1 self-start text-sm font-medium text-primary underline-offset-4 hover:underline focus-visible:underline"
          >
            View in alert queue
            <ArrowRightIcon aria-hidden="true" className="size-4" />
          </Link>
        </CardContent>
      </Card>
    </section>
  );
}
