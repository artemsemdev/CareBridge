import { render } from "@testing-library/react";
import type { RenderOptions, RenderResult } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import type { UserEvent } from "@testing-library/user-event";
import type { QueryClient } from "@tanstack/react-query";
import type { ReactElement, ReactNode } from "react";
import { AppProviders } from "@/app/providers/AppProviders";
import { createTestQueryClient } from "@/test/query-client";

export type RenderWithProvidersResult = RenderResult & {
  /** A user-event instance set up before rendering, as user-event recommends: `await user.click(button)`. */
  user: UserEvent;
  /** The test's own query cache: inspect it (`getQueryData`) or seed it (`setQueryData`). */
  queryClient: QueryClient;
};

export type RenderWithProvidersOptions = Omit<RenderOptions, "wrapper"> & {
  /** Default: a fresh `createTestQueryClient()`, so no test sees another test's cache. */
  queryClient?: QueryClient;
};

/**
 * Renders `ui` inside the app's providers (`AppProviders`), so a component sees the same context it has in the app:
 * the server-state cache (#53). It has no router: a page, or anything else that uses the router (`Link`,
 * `useSearch`), is tested through its route with `renderRoute` (src/test/router.tsx).
 */
export function renderWithProviders(
  ui: ReactElement,
  {
    queryClient = createTestQueryClient(),
    ...options
  }: RenderWithProvidersOptions = {},
): RenderWithProvidersResult {
  const user = userEvent.setup();
  function Wrapper({ children }: { children: ReactNode }) {
    return <AppProviders queryClient={queryClient}>{children}</AppProviders>;
  }
  return {
    user,
    queryClient,
    ...render(ui, { ...options, wrapper: Wrapper }),
  };
}
