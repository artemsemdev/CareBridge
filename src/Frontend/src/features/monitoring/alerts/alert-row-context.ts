import { createContext, useContext } from "react";
import type { AlertResponse } from "@/shared/api/generated/monitoring";

/**
 * What the queue's cells need besides their alert: the selection, the actions and which row is active. The columns
 * live at module scope (TanStack Table's rule), so `AlertTable` provides this to them instead of closing over it.
 */
export interface AlertRowContextValue {
  canTriage: boolean;
  selected: ReadonlySet<string>;
  toggle: (id: string) => void;
  /** The alerts with an action running: their buttons are disabled. */
  pending: ReadonlySet<string>;
  /** The row with the roving focus: only its controls are in the Tab order. */
  activeId: string | undefined;
  onAcknowledge: (alert: AlertResponse) => void;
  onResolve: (alert: AlertResponse) => void;
  onEscalationDue: ((alert: AlertResponse) => void) | undefined;
}

export const AlertRowContext = createContext<AlertRowContextValue | null>(null);

export function useAlertRow(): AlertRowContextValue {
  const value = useContext(AlertRowContext);
  if (value === null) {
    throw new Error("The queue's cells render inside AlertTable.");
  }
  return value;
}
