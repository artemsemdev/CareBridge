import { AlarmClockIcon, SirenIcon, TimerIcon } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import {
  escalationState,
  escalationText,
} from "@/features/monitoring/alerts/escalation";
import { formatReadingTime } from "@/features/monitoring/components/format";
import type { AlertResponse } from "@/shared/api/generated/monitoring";

/** How often a countdown redraws itself. Its text changes once a minute, then every second in the last minute. */
const tickMs = 1000;

interface EscalationStatusProps {
  alert: AlertResponse;
  /**
   * Called once when this alert's countdown reaches its due time while it is on screen: the page announces it. Not
   * called for an alert that was already due or escalated when it appeared.
   */
  onDue?: (alert: AlertResponse) => void;
}

/**
 * The SLA of an Open Critical alert (`escalationDueAt`, the API's raised time plus the SLA): "Escalates in 12 min",
 * "Escalation due" once the time has passed, and "Escalated" once the API has recorded it (`escalatedAt`). Nothing for
 * any other alert.
 *
 * Accessibility: the countdown is a `timer`, whose updates are never announced (`aria-live="off"`): its text is read
 * when the user reaches it, in words that change once a minute. The one announcement, when the alert crosses into
 * escalation, is the page's (`onDue`), so a screen reader is not interrupted every second.
 */
export function EscalationStatus({ alert, onDue }: EscalationStatusProps) {
  const dueAt =
    alert.status === "open" &&
    alert.escalatedAt === null &&
    alert.escalationDueAt !== null
      ? Date.parse(alert.escalationDueAt)
      : null;
  const now = useCountdownClock(dueAt, () => {
    onDue?.(alert);
  });
  const state = escalationState(alert, now);
  const text = escalationText(state);

  if (state.kind === "none" || text === undefined) {
    return null;
  }
  if (state.kind === "escalated") {
    return (
      <span className="inline-flex flex-wrap items-center gap-1 text-xs font-semibold text-status-critical">
        <SirenIcon aria-hidden="true" className="size-3.5" />
        {text}
        <time dateTime={state.at} className="font-normal text-muted-foreground">
          {formatReadingTime(state.at)}
        </time>
      </span>
    );
  }
  const Icon = state.kind === "due" ? AlarmClockIcon : TimerIcon;
  return (
    <span
      role="timer"
      aria-live="off"
      data-escalation={state.kind}
      className="inline-flex items-center gap-1 text-xs font-medium text-status-critical"
    >
      <Icon aria-hidden="true" className="size-3.5" />
      <time dateTime={alert.escalationDueAt ?? undefined}>{text}</time>
    </span>
  );
}

/**
 * The current time, redrawn every second while a countdown runs (`dueAt` is set), and `onCross` called once, from the
 * timer, when the clock passes `dueAt` after starting before it. Nothing runs for an alert that does not count down.
 */
function useCountdownClock(dueAt: number | null, onCross: () => void): number {
  const [now, setNow] = useState(Date.now);
  const onCrossRef = useRef(onCross);
  useEffect(() => {
    onCrossRef.current = onCross;
  });
  useEffect(() => {
    if (dueAt === null) {
      return undefined;
    }
    let counting = Date.now() < dueAt;
    const id = setInterval(() => {
      const next = Date.now();
      setNow(next);
      if (counting && next >= dueAt) {
        counting = false;
        onCrossRef.current();
      }
    }, tickMs);
    return () => {
      clearInterval(id);
    };
  }, [dueAt]);
  return now;
}
