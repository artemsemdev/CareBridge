import { toNumber } from "@/features/monitoring/components/grading";
import type { AlertSummaryResponse } from "@/shared/api/generated/monitoring";
import type { NavCount } from "@/shared/layout/navigation";

/**
 * The sidebar's Alerts counter from the queue's summary (`GET /v1/alerts:summarize`): the open alerts (not yet
 * acknowledged), with the critical ones shown prominently, and for screen readers "7 open, 2 critical, 1 escalated".
 */
export function alertNavCount(summary: AlertSummaryResponse): NavCount {
  // `total` is the sum of the severities; the document leaves it optional, so it is summed here when absent.
  const { low, medium, high, critical: criticalCount, total } = summary.open;
  const open = toNumber(
    total ??
      toNumber(low) +
        toNumber(medium) +
        toNumber(high) +
        toNumber(criticalCount),
  );
  const critical = toNumber(summary.open.critical);
  const escalated = toNumber(summary.escalated);
  const parts = [`${String(open)} open`];
  if (critical > 0) {
    parts.push(`${String(critical)} critical`);
  }
  if (escalated > 0) {
    parts.push(`${String(escalated)} escalated`);
  }
  return { count: open, urgent: critical, description: parts.join(", ") };
}
