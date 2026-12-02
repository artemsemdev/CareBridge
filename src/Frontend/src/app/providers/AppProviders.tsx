import { QueryClientProvider } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { useState } from "react";
import type { ReactNode } from "react";
import { createQueryClient } from "@/shared/api";

interface AppProvidersProps {
  children: ReactNode;
  /** The server-state cache. Default: one `createQueryClient()` per mounted app. Tests pass a fresh one per test. */
  queryClient?: QueryClient;
}

/**
 * The app-wide context providers, in one place: the TanStack Query cache for the API client (#53). `App` renders the
 * router (#54) inside them, with the query client `createAppRouter` made with its sign-in redirect
 * (`createQueryClient({ onUnauthorized })`).
 */
export function AppProviders({ children, queryClient }: AppProvidersProps) {
  const [client] = useState(() => queryClient ?? createQueryClient());
  return <QueryClientProvider client={client}>{children}</QueryClientProvider>;
}
