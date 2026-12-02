import { useMutation } from "@tanstack/react-query";
import {
  Outlet,
  rootRouteId,
  useLocation,
  useMatches,
  useRouteContext,
  useRouter,
} from "@tanstack/react-router";
import { toast } from "sonner";
import { returnUrlOf } from "@/app/routing/guards";
import { toErrorNotice } from "@/shared/api";
import { redirectToLogin, signOut } from "@/shared/auth/session";
import type { BreadcrumbEntry } from "@/shared/layout/AppBreadcrumbs";
import { AppShell } from "@/shared/layout/AppShell";
import type { NavCounts } from "@/shared/layout/navigation";

/**
 * The counters next to the navigation items. A placeholder: the alert (M4) and inbox (M5) counts come from their
 * contexts' APIs once those exist.
 */
const navCounts: NavCounts = {};

/**
 * The root route's component: #52's app shell, bound to the router and the session.
 *
 * - `user` is the session the root route's `beforeLoad` read from `/bff/user`; `null` shows the signed-out shell.
 * - `currentPath` and the breadcrumbs (each matched route's `staticData.breadcrumb`) follow the router's location.
 * - The sidebar, the breadcrumbs and the command palette navigate with the router (`onNavigate`), not a page load.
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
  const breadcrumbs = useMatches({
    select: (matches) =>
      matches.flatMap((match): BreadcrumbEntry[] =>
        match.staticData.breadcrumb === undefined
          ? []
          : [{ label: match.staticData.breadcrumb, href: match.pathname }],
      ),
  });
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
