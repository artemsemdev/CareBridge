import { useSyncExternalStore } from "react";

const MOBILE_BREAKPOINT = 768;
const MOBILE_QUERY = `(max-width: ${String(MOBILE_BREAKPOINT - 1)}px)`;

// CareBridge: shadcn/ui's version sets state in an effect, which the React Compiler rules reject
// (react-hooks/set-state-in-effect). useSyncExternalStore subscribes to the media query instead, with the same result.
function subscribe(onChange: () => void): () => void {
  if (typeof window.matchMedia !== "function") {
    return () => undefined;
  }
  const query = window.matchMedia(MOBILE_QUERY);
  query.addEventListener("change", onChange);
  return () => {
    query.removeEventListener("change", onChange);
  };
}

function isMobileViewport(): boolean {
  return window.innerWidth < MOBILE_BREAKPOINT;
}

/** True below the `md` breakpoint (768 px), where the sidebar becomes a sheet. */
export function useIsMobile(): boolean {
  return useSyncExternalStore(subscribe, isMobileViewport);
}
