import type { QueryClient } from "@tanstack/react-query";
import { createRouter } from "@tanstack/react-router";
import type { RouterHistory } from "@tanstack/react-router";
import { returnUrlOf } from "@/app/routing/guards";
import { NotFoundPage } from "@/app/routing/NotFoundPage";
import { RouteErrorComponent } from "@/app/routing/RouteErrorComponent";
import { RoutePendingComponent } from "@/app/routing/RoutePendingComponent";
import { routeTree } from "@/routeTree.gen";
import { createQueryClient } from "@/shared/api";
import type { QueryClientOptions } from "@/shared/api";
import { redirectToLogin } from "@/shared/auth/session";

/**
 * What every route's `beforeLoad`, `loader` and component can read from the router context before the root route
 * runs. The root route's `beforeLoad` adds `session` (src/routes/__root.tsx), and the guards add `user` for the
 * routes that need a signed-in user (src/app/routing/guards.ts).
 */
export interface RouterContext {
  /** The app's server-state cache, for `ensureQueryData` and `prefetchQuery` in loaders. */
  queryClient: QueryClient;
}

export interface CreateAppRouterOptions {
  /** Default: the browser's history. Tests pass `createMemoryHistory({ initialEntries: ["/cases?status=active"] })`. */
  history?: RouterHistory;
  /** Default: `createQueryClient`. Tests pass `createTestQueryClient` (no retries). */
  createQueryClient?: (options: QueryClientOptions) => QueryClient;
}

/**
 * Creates the app's router and its query client. They are made together because the query client's
 * `onUnauthorized` hook needs the router: when an API call returns `401` (the BFF session expired while the app was
 * open), the browser goes to the sign-in, which comes back to the current route, filters included. The first `401`
 * starts the redirect; the others, from queries that fail at the same time, are ignored.
 */
export function createAppRouter({
  history,
  createQueryClient: makeQueryClient = createQueryClient,
}: CreateAppRouterOptions = {}) {
  let redirecting = false;
  const queryClient = makeQueryClient({
    onUnauthorized: () => {
      if (redirecting) {
        return;
      }
      redirecting = true;
      redirectToLogin(returnUrlOf(router.state.location));
    },
  });

  const router = createRouter({
    routeTree,
    history,
    context: { queryClient },
    // TanStack Query decides when data is stale, not the router's own loader cache (TanStack's Query integration).
    defaultPreloadStaleTime: 0,
    // The route-level states (#52's skeletons and problem details), for every route that does not set its own.
    defaultPendingComponent: RoutePendingComponent,
    defaultErrorComponent: RouteErrorComponent,
    defaultNotFoundComponent: NotFoundPage,
  });
  return router;
}

export type AppRouter = ReturnType<typeof createAppRouter>;

declare module "@tanstack/react-router" {
  // Types `Link`, `useNavigate`, `useSearch` and the rest with the app's routes.
  interface Register {
    router: AppRouter;
  }
  // What a route may declare in `staticData` (read by the shell in src/routes/__root.tsx).
  interface StaticDataRouteOption {
    /** The route's label in the breadcrumb trail. A route without one adds no step. */
    breadcrumb?: string;
  }
}
