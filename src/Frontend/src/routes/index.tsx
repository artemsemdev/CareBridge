import { createFileRoute } from "@tanstack/react-router";
import { HomePage } from "@/app/HomePage";

/**
 * `/`: the home page. It has no guard: an anonymous visitor sees the signed-out home page with a Sign in button
 * instead of being sent to the identity provider, so that the sign-out, which ends on `/`, really ends signed out.
 */
export const Route = createFileRoute("/")({
  staticData: { breadcrumb: "Home" },
  component: HomeRoute,
});

function HomeRoute() {
  const session = Route.useRouteContext({
    select: (context) => context.session,
  });
  return <HomePage user={session} />;
}
