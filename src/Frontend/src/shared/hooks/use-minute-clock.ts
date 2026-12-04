import { createContext, useContext, useEffect, useState } from "react";

/** How often relative times redraw ("Due in 45 min", "5 min ago"): their words change at most once a minute. */
export const minuteClockInterval = 60_000;

/**
 * A fixed time for every `useMinuteClock` below it, in milliseconds since the epoch: the stories set one, so their
 * relative times and visual baselines do not change with the day they run. The app never sets it.
 */
export const FixedNowContext = createContext<number | undefined>(undefined);

/** The current time, redrawn once a minute, for relative times (a task's due time, a notification's age). */
export function useMinuteClock(): number {
  const fixedNow = useContext(FixedNowContext);
  const [now, setNow] = useState(Date.now);
  useEffect(() => {
    if (fixedNow !== undefined) {
      return undefined;
    }
    const id = setInterval(() => {
      setNow(Date.now());
    }, minuteClockInterval);
    return () => {
      clearInterval(id);
    };
  }, [fixedNow]);
  return fixedNow ?? now;
}
