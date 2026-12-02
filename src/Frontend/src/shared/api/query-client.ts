import { MutationCache, QueryCache, QueryClient } from "@tanstack/react-query";
import {
  ApiError,
  NetworkError,
  UnauthorizedError,
} from "@/shared/api/api-error";

/** How long fetched data counts as fresh: no refetch on mount or window focus within this time. */
export const defaultStaleTime = 30_000;

/** At most this many retries (so four attempts) for a failure worth retrying. */
export const maxRetries = 3;

/** Statuses that can succeed on a later attempt without any change to the request. */
const retryableStatuses = new Set([408, 429, 502, 503, 504]);

/**
 * The retry policy of every query: retry what a later attempt can fix, never what it cannot.
 *
 * - `NetworkError` (no response) and `408`, `429`, `502`, `503`, `504` are retried, up to `maxRetries` times, with
 *   TanStack Query's exponential back-off.
 * - Every other `4xx` is final: a bad request, a missing item, a forbidden action or an expired session (`401`)
 *   gives the same answer again.
 * - `500` is not retried either: an unhandled exception in the service usually repeats, and its `traceId` is what
 *   the user needs.
 * - Anything else (a bug in a `queryFn`) is not retried.
 */
export function shouldRetry(failureCount: number, error: unknown): boolean {
  if (failureCount >= maxRetries) {
    return false;
  }
  if (error instanceof NetworkError) {
    return true;
  }
  return error instanceof ApiError && retryableStatuses.has(error.status);
}

export interface QueryClientOptions {
  /**
   * Called for every `401` from a query or a mutation: the BFF session has ended. The router (#54) passes the login
   * redirect here. Without it the error only reaches the component, like any other.
   */
  onUnauthorized?: (error: UnauthorizedError) => void;
}

/**
 * Creates the app's `QueryClient` with the CareBridge defaults: `staleTime` of 30 s, `shouldRetry` for queries, no
 * retries for mutations (a write is retried by the user, with the same `Idempotency-Key` where the endpoint takes
 * one), and the `onUnauthorized` hook on both caches.
 */
export function createQueryClient({
  onUnauthorized,
}: QueryClientOptions = {}): QueryClient {
  const handleError = (error: unknown) => {
    if (error instanceof UnauthorizedError) {
      onUnauthorized?.(error);
    }
  };
  return new QueryClient({
    queryCache: new QueryCache({ onError: handleError }),
    mutationCache: new MutationCache({ onError: handleError }),
    defaultOptions: {
      queries: {
        staleTime: defaultStaleTime,
        retry: shouldRetry,
      },
      mutations: {
        retry: false,
      },
    },
  });
}
