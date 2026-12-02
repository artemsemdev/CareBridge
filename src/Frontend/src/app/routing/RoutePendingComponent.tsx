import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";

/**
 * What a route shows while its guard, its loader or its code-split chunk is still loading, after the router's
 * `pendingMs` (1 s by default, so fast navigations show nothing): #52's skeleton, announced once to screen readers.
 */
export function RoutePendingComponent() {
  return <LoadingSkeleton variant="list" label="Loading the page…" />;
}
