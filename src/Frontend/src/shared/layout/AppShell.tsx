import { useState } from "react";
import type { ReactNode } from "react";
import type { CurrentUser } from "@/shared/auth/types";
import type {
  DemoPersonaKey,
  DemoPersonaProfile,
} from "@/shared/demo/persona-profiles";
import type { BreadcrumbEntry } from "@/shared/layout/AppBreadcrumbs";
import { AppHeader } from "@/shared/layout/AppHeader";
import { AppSidebar } from "@/shared/layout/AppSidebar";
import { CommandPalette } from "@/shared/layout/CommandPalette";
import {
  activeNavItem,
  navigation as defaultNavigation,
  visibleNavigation,
} from "@/shared/layout/navigation";
import type { NavCounts, NavItem } from "@/shared/layout/navigation";
import { ErrorBoundary } from "@/shared/states/ErrorBoundary";
import { SidebarInset, SidebarProvider } from "@/shared/ui/sidebar";
import { Toaster } from "@/shared/ui/sonner";
import { TooltipProvider } from "@/shared/ui/tooltip";

/** The id of the main content, the target of the skip link. */
export const MAIN_CONTENT_ID = "main-content";

export interface AppShellProps {
  /**
   * The signed-in user, shaped like `/bff/user`, or `null` when nobody is signed in: then the shell shows no
   * navigation, only the app's name, the theme choice and (with `onSignIn`) a sign-in button.
   */
  user: CurrentUser | null;
  /** The current location's path; selects the active navigation item. */
  currentPath: string;
  /** The navigation entries, before filtering by permission. Defaults to the app's navigation (navigation.ts). */
  navigation?: readonly NavItem[];
  /** The counters next to the navigation items (open alerts, unread notifications, ...). */
  counts?: NavCounts;
  /**
   * Controls the header shows before the command palette button while a user is signed in: the app passes the
   * notification bell (#82).
   */
  headerActions?: ReactNode;
  /** The breadcrumb trail. Defaults to the active navigation item. */
  breadcrumbs?: readonly BreadcrumbEntry[];
  /**
   * Opens a screen: a sidebar or breadcrumb link (a plain left click) or a command palette choice. The app passes the
   * router's navigate (#54). Without it, the links are ordinary links and the palette loads the page.
   */
  onNavigate?: (href: string) => void;
  onSignIn?: () => void;
  onSignOut?: () => void;
  /**
   * A notice above the header on every page, signed in or not: the app passes the synthetic-data banner (#100).
   */
  notice?: ReactNode;
  /** Starts the product tour from the user menu (#100). Without it the menu has no tour item. */
  onStartTour?: () => void;
  /**
   * The demo personas the user menu offers to switch to (#100): the demo sign-in's personas other than the user's own.
   * Empty or absent outside a demo.
   */
  switchPersonas?: readonly DemoPersonaProfile[];
  /** Signs out and in again as the persona (#100). */
  onSwitchPersona?: (persona: DemoPersonaKey) => void;
  /** The page content, rendered in the main landmark inside an error boundary. */
  children: ReactNode;
}

function navigateByPageLoad(href: string) {
  window.location.assign(href);
}

/**
 * The app shell: skip link, sidebar navigation (filtered by the user's permissions, with counters), header with
 * breadcrumbs, command palette and user menu, the main landmark with an error boundary, and the toast host. Must be
 * rendered inside a ThemeProvider.
 */
export function AppShell({
  user,
  currentPath,
  navigation = defaultNavigation,
  counts = {},
  headerActions,
  breadcrumbs,
  onNavigate,
  onSignIn,
  onSignOut,
  notice,
  onStartTour,
  switchPersonas,
  onSwitchPersona,
  children,
}: AppShellProps) {
  const [paletteOpen, setPaletteOpen] = useState(false);
  const items = visibleNavigation(user, navigation);
  const active = activeNavItem(items, currentPath);
  const trail =
    breadcrumbs ?? (active === undefined ? [] : [{ label: active.label }]);

  return (
    // The sidebar's collapsed icons show their labels as tooltips.
    <TooltipProvider>
      <SidebarProvider>
        <a
          href={`#${MAIN_CONTENT_ID}`}
          onClick={(event) => {
            // Move the focus in script: the router (#54) and Storybook's frame do not leave fragment navigation to
            // the browser, and the next Tab must start in the main content.
            event.preventDefault();
            document.getElementById(MAIN_CONTENT_ID)?.focus();
          }}
          className="sr-only z-50 rounded-md bg-background px-3 py-2 text-sm font-medium text-foreground shadow focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus-visible:ring-3 focus-visible:ring-ring"
        >
          Skip to content
        </a>
        {user !== null && (
          <AppSidebar
            items={items}
            activeId={active?.id}
            counts={counts}
            onNavigate={onNavigate}
          />
        )}
        <SidebarInset>
          {notice}
          <AppHeader
            user={user}
            breadcrumbs={trail}
            actions={headerActions}
            onNavigate={onNavigate}
            onOpenCommandPalette={() => {
              setPaletteOpen(true);
            }}
            onSignIn={onSignIn}
            onSignOut={onSignOut}
            onStartTour={onStartTour}
            switchPersonas={switchPersonas}
            onSwitchPersona={onSwitchPersona}
          />
          <main
            id={MAIN_CONTENT_ID}
            tabIndex={-1}
            className="flex flex-1 flex-col p-4 outline-none md:p-6"
          >
            <ErrorBoundary resetKeys={[currentPath]}>{children}</ErrorBoundary>
          </main>
        </SidebarInset>
        {user !== null && (
          <CommandPalette
            open={paletteOpen}
            onOpenChange={setPaletteOpen}
            items={items}
            onNavigate={onNavigate ?? navigateByPageLoad}
          />
        )}
        <Toaster />
      </SidebarProvider>
    </TooltipProvider>
  );
}
