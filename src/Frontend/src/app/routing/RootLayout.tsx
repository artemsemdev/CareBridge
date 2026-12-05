import { useMutation, useQuery } from "@tanstack/react-query";
import {
  Outlet,
  rootRouteId,
  useLocation,
  useMatches,
  useRouteContext,
  useRouter,
} from "@tanstack/react-router";
import { useEffect, useState } from "react";
import { toast } from "sonner";
import { tourStepsFor } from "@/app/demo/tour-steps";
import { useLiveUpdates } from "@/app/live/use-live-updates";
import { returnUrlOf } from "@/app/routing/guards";
import { pageTitle } from "@/app/routing/page-title";
import { RouteAnnouncer } from "@/app/routing/RouteAnnouncer";
import { taskNavCount, taskSummaryQueryOptions } from "@/features/coordination";
import { alertNavCount, alertSummaryQueryOptions } from "@/features/monitoring";
import {
  NotificationBell,
  unreadNotificationCountQueryOptions,
} from "@/features/notifications";
import { toErrorNotice } from "@/shared/api";
import { hasPermission } from "@/shared/auth/permissions";
import { redirectToLogin, signOut } from "@/shared/auth/session";
import {
  demoPersonasQueryOptions,
  demoStatusQueryOptions,
} from "@/shared/demo/demo-api";
import {
  clearPendingPersona,
  clearTourPending,
  isTourPending,
  setPendingPersona,
} from "@/shared/demo/demo-session";
import { profilesFor } from "@/shared/demo/persona-profiles";
import { SyntheticDataBanner } from "@/shared/demo/SyntheticDataBanner";
import type { BreadcrumbEntry } from "@/shared/layout/AppBreadcrumbs";
import { AppShell } from "@/shared/layout/AppShell";
import type { NavCounts } from "@/shared/layout/navigation";
import { ProductTour } from "@/shared/tour/ProductTour";

/**
 * The root route's component: #52's app shell, bound to the router and the session.
 *
 * - The counters next to the navigation items: Alerts shows the open alerts of `GET /v1/alerts:summarize` (#75), for
 *   users with `alerts.read`, critical ones first; the query refreshes on each live push (every 30 seconds without the live connection) and on window focus, and every
 *   triage action and recorded reading invalidates it. Tasks shows the user's active tasks of
 *   `GET /v1/tasks:summarize?assignee=me` (#82), for `coordination.read`, overdue ones first; Inbox the unread
 *   notifications of `GET /v1/notifications:countUnread`, for `notifications.inbox`. Both refresh the same way, on
 *   their context's live pushes (`taskChanged`, `notificationReceived`), every 30 seconds without the live
 *   connection, and after every change made in the SPA.
 * - The notification bell (#82) in the header, for `notifications.inbox`: every persona, Ava included.
 * - `user` is the session the root route's `beforeLoad` read from `/bff/user`; `null` shows the signed-out shell.
 * - `currentPath` and the breadcrumbs (each matched route's `staticData.breadcrumb`) follow the router's location.
 * - The sidebar, the breadcrumbs and the command palette navigate with the router (`onNavigate`), not a page load.
 * - Live updates (#81): while a user is signed in, one connection to the BFF's hub refreshes the alerts, notifications
 *   and tasks as they change and toasts what the user should see at once (`useLiveUpdates`).
 * - The page's title (`pageTitle`, from the breadcrumbs, or the 403, 404 or error page shown) is the document's title,
 *   and a navigation to another page is announced to screen readers (`RouteAnnouncer`).
 * - Sign in is a browser navigation to `/bff/login`, back to the current page; sign out posts to `/bff/logout`
 *   and then follows the identity provider's logout URL. A failed sign-out shows a toast.
 * - The demo (#100): the synthetic-data banner on every page, with the demo data's last reset from
 *   `GET /bff/demo/status` when the BFF reports it; the product tour for the user's role, from the user menu and once
 *   after a one-click sign-in; and, with the BFF's demo sign-in on, the persona switcher in the user menu, which signs
 *   out and lets the landing page sign the chosen persona in.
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
  const title = useMatches({
    select: (matches) =>
      pageTitle({
        breadcrumbs: matches.flatMap((match) =>
          match.staticData.breadcrumb === undefined
            ? []
            : [match.staticData.breadcrumb],
        ),
        // Only the root route matches an address no route knows: the router shows its not-found component.
        notFound:
          matches.length <= 1 ||
          matches.some((match) => match.status === "notFound"),
        error: matches.find((match) => match.status === "error")?.error,
      }),
  });
  const canReadAlerts = hasPermission(session, "alerts.read");
  const alertSummary = useQuery({
    ...alertSummaryQueryOptions(),
    enabled: canReadAlerts,
  });
  const canReadTasks = hasPermission(session, "coordination.read");
  const taskSummary = useQuery({
    ...taskSummaryQueryOptions(),
    enabled: canReadTasks,
  });
  const hasInbox = hasPermission(session, "notifications.inbox");
  const unreadCount = useQuery({
    ...unreadNotificationCountQueryOptions(),
    enabled: hasInbox,
  });
  const navCounts: NavCounts = {
    ...(canReadAlerts && alertSummary.data !== undefined
      ? { alerts: alertNavCount(alertSummary.data) }
      : {}),
    ...(canReadTasks && taskSummary.data !== undefined
      ? { tasks: taskNavCount(taskSummary.data) }
      : {}),
    ...(hasInbox && unreadCount.data !== undefined
      ? { inbox: Number(unreadCount.data.unreadCount) }
      : {}),
  };
  const signOutMutation = useMutation({
    mutationFn: signOut,
    onError: (error) => {
      clearPendingPersona();
      const notice = toErrorNotice(error);
      toast.error(notice.title, { description: notice.description });
    },
  });
  const demoStatus = useQuery(demoStatusQueryOptions());
  const demoPersonas = useQuery({
    ...demoPersonasQueryOptions(),
    enabled: session !== null,
  });
  const switchPersonas =
    session === null
      ? []
      : profilesFor(demoPersonas.data ?? []).filter(
          (profile) => !session.roles.includes(profile.role),
        );
  // The tour starts once after a one-click sign-in (the flag survives the sign-in's page loads), and from the menu.
  const [tourOpen, setTourOpen] = useState(
    () => session !== null && isTourPending(),
  );
  useEffect(() => {
    clearTourPending();
  }, []);
  const tourSteps = session === null ? [] : tourStepsFor(session);

  return (
    <AppShell
      user={session}
      currentPath={location.pathname}
      breadcrumbs={breadcrumbs}
      counts={navCounts}
      headerActions={hasInbox ? <NotificationBell /> : undefined}
      onNavigate={(href) => {
        void router.navigate({ href });
      }}
      onSignIn={() => {
        redirectToLogin(returnUrlOf(location));
      }}
      onSignOut={() => {
        signOutMutation.mutate();
      }}
      notice={
        <SyntheticDataBanner lastResetAt={demoStatus.data?.lastResetAt} />
      }
      onStartTour={
        tourSteps.length > 0
          ? () => {
              setTourOpen(true);
            }
          : undefined
      }
      switchPersonas={switchPersonas}
      onSwitchPersona={(persona) => {
        setPendingPersona(persona);
        signOutMutation.mutate();
      }}
    >
      <RouteAnnouncer title={title} />
      <Outlet />
      {tourOpen && tourSteps.length > 0 && (
        <ProductTour
          steps={tourSteps}
          onClose={() => {
            setTourOpen(false);
          }}
        />
      )}
    </AppShell>
  );
}
