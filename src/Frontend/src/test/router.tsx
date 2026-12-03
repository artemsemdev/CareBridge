import { render } from "@testing-library/react";
import type { RenderResult } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import type { UserEvent } from "@testing-library/user-event";
import type { QueryClient } from "@tanstack/react-query";
import { createMemoryHistory } from "@tanstack/react-router";
import { App } from "@/app/App";
import { createAppRouter } from "@/app/router";
import type { AppRouter } from "@/app/router";
import { sessionHandler } from "@/shared/auth/testing/bff-session";
import type { CurrentUser } from "@/shared/auth/types";
import { stubLayoutApis, stubMatchMedia } from "@/shared/testing/browser-apis";
import { server } from "@/test/msw/server";
import { createTestQueryClient } from "@/test/query-client";

export interface RenderRouteOptions {
  /**
   * Who is signed in: one of `demoPersonas`. Without it, `GET /bff/user` answers as the test's MSW handlers do: `401`
   * (anonymous) by default (src/test/msw/handlers.ts), or whatever the test set with `server.use(...)` before.
   */
  user?: CurrentUser;
}

export type RenderRouteResult = RenderResult & {
  /** The app's router, on a memory history: `router.state.location`, `router.navigate(...)`, `router.history`. */
  router: AppRouter;
  /** The router's query client (`createTestQueryClient`: no retries), with the app's `onUnauthorized` redirect. */
  queryClient: QueryClient;
  /** A user-event instance set up before rendering. */
  user: UserEvent;
};

/**
 * Renders the whole app (`App`: providers, router, shell and routes) at `path`, which may carry a query string
 * (`"/cases?status=active&patientRef=PT-9000"`), on a memory history, signed in as `user` (anonymous without). The router loads
 * asynchronously: wait for the page with `findBy...` queries. Stub `window.location.assign` (`stubLocationAssign`)
 * in tests that expect a sign-in or sign-out redirect. See how-to-write-tests §8, "Router tests".
 */
export function renderRoute(
  path: string,
  { user }: RenderRouteOptions = {},
): RenderRouteResult {
  stubMatchMedia();
  stubLayoutApis();
  if (user !== undefined) {
    server.use(sessionHandler(user));
  }
  const router = createAppRouter({
    history: createMemoryHistory({ initialEntries: [path] }),
    createQueryClient: createTestQueryClient,
  });
  const events = userEvent.setup();
  return {
    router,
    queryClient: router.options.context.queryClient,
    user: events,
    ...render(<App router={router} />),
  };
}
