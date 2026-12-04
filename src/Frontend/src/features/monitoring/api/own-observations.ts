/**
 * The readings this tab recorded (`recordObservationMutationOptions`), by observation id, so the live updates hook
 * (#81) can tell an alert the user caused from one raised by someone else's reading or a device: the record form
 * already says when a reading is abnormal, so the user's own alert gets no toast. Kept in memory for the page's
 * lifetime, the newest `ownObservationLimit` only.
 */
const ownObservations = new Set<string>();

/** How many recorded readings are remembered; the alert of a reading arrives within seconds. */
export const ownObservationLimit = 100;

/** Remembers that this tab recorded the reading `observationId`. */
export function markOwnObservation(observationId: string): void {
  ownObservations.delete(observationId);
  ownObservations.add(observationId);
  if (ownObservations.size > ownObservationLimit) {
    const oldest = ownObservations.values().next().value;
    if (oldest !== undefined) {
      ownObservations.delete(oldest);
    }
  }
}

/** `true` when this tab recorded the reading `observationId`. */
export function isOwnObservation(observationId: string): boolean {
  return ownObservations.has(observationId);
}
