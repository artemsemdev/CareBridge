// Test-only: synthetic alerts (ADR-010) for the alert queue's tests and stories, as the Monitoring API returns them
// (`AlertResponse`). Times are relative to `fixtureNow`, the observations' fixed clock.
import {
  fixtureCaseId,
  fixtureNow,
} from "@/features/monitoring/testing/observation-fixtures";
import type {
  AlertResponse,
  Severity,
} from "@/shared/api/generated/monitoring";

/** The default critical acknowledgement SLA of the API (`Monitoring:Alerts:CriticalAcknowledgementSla`). */
export const fixtureSlaMinutes = 15;

const minute = 60_000;

/** A synthetic alert id: `019ae1a0-0000-7000-8000-000000000042`. */
export function alertId(n: number): string {
  return `019ae1a0-0000-7000-8000-${String(n).padStart(12, "0")}`;
}

/** The time `minutes` before `fixtureNow`, as the API writes it. */
export function minutesAgo(minutes: number, now: string = fixtureNow): string {
  return new Date(Date.parse(now) - minutes * minute).toISOString();
}

const titles: Record<Severity, string> = {
  critical: "Critical oxygen saturation",
  high: "High heart rate",
  medium: "Raised body temperature",
  low: "Low heart rate",
};

/**
 * An alert as the API returns it: open, raised `raisedMinutesAgo` before `fixtureNow`, with the `escalationDueAt` the
 * API sets on an Open Critical alert (raised time plus 15 minutes). Overrides replace any field.
 */
export function buildAlert(
  n: number,
  {
    severity = "high",
    raisedMinutesAgo = 10,
    ...overrides
  }: Partial<AlertResponse> & { raisedMinutesAgo?: number } = {},
): AlertResponse {
  const raisedAt = minutesAgo(raisedMinutesAgo);
  const status = overrides.status ?? "open";
  return {
    id: alertId(n),
    caseId: fixtureCaseId,
    type: "threshold",
    severity,
    status,
    title: titles[severity],
    description: `Synthetic ${severity} alert ${String(n)}.`,
    ruleId: "threshold.heart-rate",
    ruleVersion: 1,
    observationCode: "8867-4",
    observationId: null,
    observationIds: [],
    evidence: null,
    milestoneId: null,
    raisedAt,
    lastOccurredAt: raisedAt,
    repeatCount: 0,
    acknowledgedAt: null,
    acknowledgedBy: null,
    resolvedAt: null,
    resolvedBy: null,
    resolutionNote: null,
    escalatedAt: null,
    escalationDueAt:
      severity === "critical" && status === "open"
        ? new Date(
            Date.parse(raisedAt) + fixtureSlaMinutes * minute,
          ).toISOString()
        : null,
    etag: '"1"',
    ...overrides,
  };
}

/**
 * A queue with every severity, status and escalation state, in the API's triage order (severity descending, then the
 * oldest first): an escalated critical alert, one counting down (due in 9 minutes), high alerts open and
 * acknowledged, a medium trend, a low missed milestone.
 */
export const sampleAlerts: readonly AlertResponse[] = [
  buildAlert(1, {
    severity: "critical",
    raisedMinutesAgo: 40,
    escalatedAt: minutesAgo(25),
  }),
  buildAlert(2, { severity: "critical", raisedMinutesAgo: 6 }),
  buildAlert(3, {
    severity: "high",
    raisedMinutesAgo: 90,
    title: "High systolic blood pressure",
  }),
  buildAlert(4, {
    severity: "high",
    raisedMinutesAgo: 30,
    status: "acknowledged",
    acknowledgedAt: minutesAgo(20),
    acknowledgedBy: "synthetic-persona-cora",
  }),
  buildAlert(5, {
    severity: "medium",
    raisedMinutesAgo: 120,
    type: "trend",
    title: "Weight gain of more than 2 kg in 48 hours",
    ruleId: "trend.weight-gain",
    repeatCount: 2,
  }),
  buildAlert(6, {
    severity: "low",
    raisedMinutesAgo: 300,
    type: "missedMilestone",
    title: "Missed milestone: follow-up call",
    ruleId: null,
    ruleVersion: null,
    observationCode: null,
  }),
];

const timeFields = [
  "raisedAt",
  "lastOccurredAt",
  "acknowledgedAt",
  "resolvedAt",
  "escalatedAt",
  "escalationDueAt",
] as const;

/**
 * The alerts with every time moved so that `fixtureNow` is the browser's now: for stories, whose clock is real, of a
 * countdown that is running. Not for visual stories, whose raised times must not change.
 */
export function atRealTime(alerts: readonly AlertResponse[]): AlertResponse[] {
  const shift = Date.now() - Date.parse(fixtureNow);
  return alerts.map((alert) => {
    const moved = { ...alert };
    for (const field of timeFields) {
      const value = alert[field];
      if (value !== null) {
        moved[field] = new Date(Date.parse(value) + shift).toISOString();
      }
    }
    return moved;
  });
}

/**
 * The sample queue as a visual story shows it, the same whenever it runs: the critical alert that counts down in
 * `sampleAlerts` is past its due time instead ("Escalation due"), which does not depend on the clock.
 */
export const visualSampleAlerts: readonly AlertResponse[] = sampleAlerts.map(
  (alert) =>
    alert.id === alertId(2)
      ? { ...alert, escalationDueAt: minutesAgo(60 * 24 * 365) }
      : alert,
);

/** `count` open alerts of mixed severities, for paging and keyboard tests: alert 1 is the oldest critical. */
export function manyAlerts(count: number): AlertResponse[] {
  const order: Severity[] = ["critical", "high", "medium", "low"];
  return Array.from({ length: count }, (_, index) =>
    buildAlert(index + 1, {
      severity: order[index % order.length] ?? "low",
      raisedMinutesAgo: 5 + index,
      title: `Alert ${String(index + 1)}`,
      // Due far ahead, so no countdown crosses during a test.
      ...(index % order.length === 0
        ? { escalationDueAt: minutesAgo(-600) }
        : {}),
    }),
  );
}
