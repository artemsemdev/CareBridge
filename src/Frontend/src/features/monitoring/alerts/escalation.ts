import type { AlertResponse } from "@/shared/api/generated/monitoring";

/**
 * Where an alert stands against the critical acknowledgement SLA (monitoring README, "Lifecycle"): an Open Critical
 * alert escalates when nobody acknowledged it by `escalationDueAt` (raised time plus the SLA, from the API).
 *
 * - `none`: the alert does not escalate (not Critical, or acknowledged or resolved).
 * - `counting`: Open, due in `remainingMs`.
 * - `due`: the due time has passed, but the API has not recorded the escalation yet (it runs on a scheduled message).
 * - `escalated`: the API recorded it at `at`; the alert stays Open.
 */
export type EscalationState =
  | { kind: "none" }
  | { kind: "counting"; remainingMs: number }
  | { kind: "due" }
  | { kind: "escalated"; at: string };

export function escalationState(
  alert: Pick<AlertResponse, "status" | "escalatedAt" | "escalationDueAt">,
  now: number,
): EscalationState {
  if (alert.status !== "open") {
    return { kind: "none" };
  }
  if (alert.escalatedAt !== null) {
    return { kind: "escalated", at: alert.escalatedAt };
  }
  if (alert.escalationDueAt === null) {
    return { kind: "none" };
  }
  const remainingMs = Date.parse(alert.escalationDueAt) - now;
  return remainingMs > 0 ? { kind: "counting", remainingMs } : { kind: "due" };
}

const minute = 60_000;

/**
 * The time left before an escalation, in words that change rarely: whole minutes, rounded up ("Escalates in 15 min"),
 * then seconds in the last minute ("Escalates in 40 s"). Screen readers read the same text as the screen.
 */
export function formatRemaining(remainingMs: number): string {
  if (remainingMs >= minute) {
    const minutes = Math.ceil(remainingMs / minute);
    return minutes >= 120
      ? `Escalates in ${String(Math.floor(minutes / 60))} h ${String(minutes % 60)} min`
      : `Escalates in ${String(minutes)} min`;
  }
  return `Escalates in ${String(Math.max(1, Math.ceil(remainingMs / 1000)))} s`;
}

/** The text of each state, as the queue and the case's panel show it. */
export function escalationText(state: EscalationState): string | undefined {
  switch (state.kind) {
    case "none":
      return undefined;
    case "counting":
      return formatRemaining(state.remainingMs);
    case "due":
      return "Escalation due";
    case "escalated":
      return "Escalated";
  }
}
