import { createRootRouteWithContext } from "@tanstack/react-router";
import type { RouterContext } from "@/app/router";
import { RootErrorComponent } from "@/app/routing/RootErrorComponent";
import { RootLayout } from "@/app/routing/RootLayout";
import { sessionQueryOptions } from "@/shared/auth/session";

/**
 * The root of the route tree. Its `beforeLoad` runs before every navigation and puts the session in the context of
 * every route: the user from `/bff/user`, or `null` for an anonymous visitor. The query is cached for the page's
 * lifetime (`sessionQueryOptions`), so only the first navigation waits for the BFF.
 */
export const Route = createRootRouteWithContext<RouterContext>()({
  beforeLoad: async ({ context }) => ({
    session: await context.queryClient.query(sessionQueryOptions()),
  }),
  component: RootLayout,
  errorComponent: RootErrorComponent,
});
