import { QueryClientProvider } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import type { ReactNode } from "react";
import { createQueryClient } from "@/shared/api";
import type { QueryClientOptions } from "@/shared/api";

/**
 * The app's `QueryClient` (`createQueryClient`, same defaults and `onUnauthorized` hook) without retries, so a test
 * of an error state does not wait for the back-off. Tests that check the retry policy itself use `shouldRetry`.
 */
export function createTestQueryClient(
  options: QueryClientOptions = {},
): QueryClient {
  const queryClient = createQueryClient(options);
  const defaults = queryClient.getDefaultOptions();
  queryClient.setDefaultOptions({
    ...defaults,
    queries: { ...defaults.queries, retry: false },
  });
  return queryClient;
}

/**
 * A `wrapper` for `renderHook` with a fresh test cache:
 * `renderHook(() => useQuery(options), { wrapper: createQueryWrapper() })`.
 */
export function createQueryWrapper(
  queryClient: QueryClient = createTestQueryClient(),
) {
  return function QueryWrapper({ children }: { children: ReactNode }) {
    return (
      <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    );
  };
}
