import { createFileRoute, redirect } from "@tanstack/react-router";
import { HomePage } from "@/app/HomePage";
import { landingNavItem } from "@/shared/layout/navigation";

/**
 * `/`: the home page. It has no guard: an anonymous visitor sees the signed-out home page with a Sign in button
 * instead of being sent to the identity provider, so that the sign-out, which ends on `/`, really ends signed out.
 *
 * A signed-in user whose role lands elsewhere (`landingByRole`: the operations manager on the dashboard, #87) is sent
 * there, replacing `/` in the history, so the sign-in (which returns to `/`), the Home link and the address all open
 * the role's default view, and the back button does not bounce through `/`.
 */
export const Route = createFileRoute("/")({
  staticData: { breadcrumb: "Home" },
  beforeLoad: ({ context, preload }) => {
    const landing = landingNavItem(context.session);
    if (!preload && landing !== undefined && landing.href !== "/") {
      redirect({ href: landing.href, replace: true, throw: true });
    }
  },
  component: HomeRoute,
});

function HomeRoute() {
  const session = Route.useRouteContext({
    select: (context) => context.session,
  });
  return <HomePage user={session} />;
}
