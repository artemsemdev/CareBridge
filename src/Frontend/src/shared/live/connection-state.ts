import { useSyncExternalStore } from "react";

/**
 * The state of the live connection to the BFF's hub (#81):
 *
 * - `connected`: pushes arrive; the lists rely on them and poll only as a safety net.
 * - `reconnecting`: the connection dropped and the client is trying again (with back-off); the lists poll as before.
 * - `disconnected`: no connection: signed out, not started yet, or the hub unreachable.
 */
export type LiveConnectionState = "connected" | "reconnecting" | "disconnected";

let state: LiveConnectionState = "disconnected";
const listeners = new Set<() => void>();

/** The current state, for code outside React (`refetchInterval`). */
export function getLiveConnectionState(): LiveConnectionState {
  return state;
}

/** Sets the state; only the live updates hook (src/app/live) calls it. */
export function setLiveConnectionState(next: LiveConnectionState): void {
  if (next === state) {
    return;
  }
  state = next;
  for (const listener of listeners) {
    listener();
  }
}

/** Subscribes to the state; returns the unsubscribe function (the `useSyncExternalStore` contract). */
export function subscribeLiveConnectionState(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** The state in a component, re-rendered when it changes: for a "live" indicator (#82). */
export function useLiveConnectionState(): LiveConnectionState {
  return useSyncExternalStore(
    subscribeLiveConnectionState,
    getLiveConnectionState,
    getLiveConnectionState,
  );
}

/**
 * How often a list polls while the live connection is up: pushes keep it current, so polling is only a safety net
 * for a push that was lost (the BFF's subscription is not durable, docs/decisions).
 */
export const liveSafetyNetInterval = 5 * 60_000;

/**
 * A `refetchInterval` for a query that pushes keep fresh: `base` while there is no live connection (the polling
 * fallback), `liveSafetyNetInterval` while there is. TanStack Query evaluates it after each fetch, so the live
 * updates hook refetches the polled queries when the connection drops, which brings them back to `base` at once.
 */
export function liveRefetchInterval(base: number): () => number {
  return () =>
    getLiveConnectionState() === "connected"
      ? Math.max(base, liveSafetyNetInterval)
      : base;
}
