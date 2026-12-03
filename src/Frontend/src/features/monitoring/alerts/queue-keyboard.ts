import type { QueueShortcutId } from "@/features/monitoring/alerts/queue-shortcuts";
import type { ShortcutContext } from "@/features/monitoring/alerts/use-queue-shortcuts";
import type { AlertResponse } from "@/shared/api/generated/monitoring";

/** What the queue's shortcuts act on and with: `AlertTable`'s state and the page's actions. */
export interface QueueKeyboardTarget {
  alerts: readonly AlertResponse[];
  /** The row with the roving focus. */
  active: AlertResponse | undefined;
  canTriage: boolean;
  selectionSize: number;
  focusAt: (index: number) => void;
  toggle: (id: string) => void;
  clearSelection: () => void;
  onAcknowledge: (alert: AlertResponse) => void;
  onResolve: (alert: AlertResponse) => void;
  onAcknowledgeSelected: () => void;
  onOpenCase: (alert: AlertResponse) => void;
  onShowShortcuts: () => void;
  onReachEnd?: (() => void) | undefined;
}

/**
 * Carries out one shortcut of `queue-shortcuts.ts` and returns whether it acted (the key's default is then
 * prevented). Page shortcuts act anywhere; row shortcuts only while a row holds the focus, except j and k, which bring
 * the focus into the queue from elsewhere. Triage shortcuts do nothing for a read-only role.
 */
export function runQueueShortcut(
  target: QueueKeyboardTarget,
  shortcut: QueueShortcutId,
  { row, key }: ShortcutContext,
): boolean {
  const { alerts, active, canTriage } = target;
  const index = active === undefined ? 0 : alerts.indexOf(active);
  switch (shortcut) {
    case "help":
      target.onShowShortcuts();
      return true;
    case "acknowledgeSelected":
      if (canTriage) {
        target.onAcknowledgeSelected();
      }
      return canTriage;
    default:
      break;
  }
  if (row === null) {
    if ((key === "j" || key === "k") && active !== undefined) {
      target.focusAt(index);
      return true;
    }
    return false;
  }
  switch (shortcut) {
    case "next":
      if (index === alerts.length - 1) {
        target.onReachEnd?.();
      }
      target.focusAt(index + 1);
      return true;
    case "previous":
      target.focusAt(index - 1);
      return true;
    case "first":
      target.focusAt(0);
      return true;
    case "last":
      target.focusAt(alerts.length - 1);
      return true;
    case "open":
      if (active !== undefined) {
        target.onOpenCase(active);
      }
      return true;
    default:
      return canTriage && active !== undefined
        ? runTriageShortcut(target, active, shortcut)
        : false;
  }
}

function runTriageShortcut(
  target: QueueKeyboardTarget,
  active: AlertResponse,
  shortcut: QueueShortcutId,
): boolean {
  switch (shortcut) {
    case "select":
      target.toggle(active.id);
      return true;
    case "acknowledge":
      if (active.status === "open") {
        target.onAcknowledge(active);
      }
      return true;
    case "resolve":
      if (active.status !== "resolved") {
        target.onResolve(active);
      }
      return true;
    case "clearSelection":
      if (target.selectionSize === 0) {
        return false;
      }
      target.clearSelection();
      return true;
    default:
      return false;
  }
}
