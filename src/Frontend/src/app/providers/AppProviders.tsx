import type { ReactNode } from "react";

interface AppProvidersProps {
  children: ReactNode;
}

/**
 * The app-wide context providers, in one place. Empty for now: the API client and server-state cache (#53) and the
 * router (#54) add theirs here.
 */
export function AppProviders({ children }: AppProvidersProps) {
  return children;
}
