import { useMutation, useQuery } from "@tanstack/react-query";
import {
  Outlet,
  rootRouteId,
  useLocation,
  useMatches,
  useRouteContext,
  useRouter,
} from "@tanstack/react-router";
import { toast } from "sonner";
import { useLiveUpdates } from "@/app/live/use-live-updates";
import { returnUrlOf } from "@/app/routing/guards";
import { alertNavCount, alertSummaryQueryOptions } from "@/features/monitoring";
import { toErrorNotice } from "@/shared/api";
import { hasPermission } from "@/shared/auth/permissions";
import { redirectToLogin, signOut } from "@/shared/auth/session";
import type { BreadcrumbEntry } from "@/shared/layout/AppBreadcrumbs";
import { AppShell } from "@/shared/layout/AppShell";
import type { NavCounts } from "@/shared/layout/navigation";

/**
 * The root route's component: #52's app shell, bound to the router and the session.
 *
 * - The counters next to the navigation items: Alerts shows the open alerts of `GET /v1/alerts:summarize` (#75), for
 *   users with `alerts.read`, critical ones first; the query refreshes on each live push (every 30 seconds without the live connection) and on window focus, and every
 *   triage action and recorded reading invalidates it. The inbox's (M5) comes with its context.
 * - `user` is the session the root route's `beforeLoad` read from `/bff/user`; `null` shows the signed-out shell.
 * - `currentPath` and the breadcrumbs (each matched route's `staticData.breadcrumb`) follow the router's location.
 * - The sidebar, the breadcrumbs and the command palette navigate with the router (`onNavigate`), not a page load.
 * - Live updates (#81): while a user is signed in, one connection to the BFF's hub refreshes the alerts, notifications
 *   and tasks as they change and toasts what the user should see at once (`useLiveUpdates`).
 * - Sign in is a browser navigation to `/bff/login`, back to the current page; sign out posts to `/bff/logout`
 *   and then follows the identity provider's logout URL. A failed sign-out shows a toast.
 */
export function RootLayout() {
  const session = useRouteContext({
    from: rootRouteId,
    select: (context) => context.session,
  });
  const router = useRouter();
  const location = useLocation();
  useLiveUpdates(session);
  const breadcrumbs = useMatches({
    select: (matches) =>
      matches.flatMap((match): BreadcrumbEntry[] =>
        match.staticData.breadcrumb === undefined
          ? []
          : [{ label: match.staticData.breadcrumb, href: match.pathname }],
      ),
  });
  const canReadAlerts = hasPermission(session, "alerts.read");
  const alertSummary = useQuery({
    ...alertSummaryQueryOptions(),
    enabled: canReadAlerts,
  });
  const navCounts: NavCounts =
    canReadAlerts && alertSummary.data !== undefined
      ? { alerts: alertNavCount(alertSummary.data) }
      : {};
  const signOutMutation = useMutation({
    mutationFn: signOut,
    onError: (error) => {
      const notice = toErrorNotice(error);
      toast.error(notice.title, { description: notice.description });
    },
  });

  return (
    <AppShell
      user={session}
      currentPath={location.pathname}
      breadcrumbs={breadcrumbs}
      counts={navCounts}
      onNavigate={(href) => {
        void router.navigate({ href });
      }}
      onSignIn={() => {
        redirectToLogin(returnUrlOf(location));
      }}
      onSignOut={() => {
        signOutMutation.mutate();
      }}
    >
      <Outlet />
    </AppShell>
  );
}
