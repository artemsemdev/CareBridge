import { LogInIcon, SearchIcon } from "lucide-react";
import type { ReactNode } from "react";
import type { CurrentUser } from "@/shared/auth/types";
import type {
  DemoPersonaKey,
  DemoPersonaProfile,
} from "@/shared/demo/persona-profiles";
import { AppBreadcrumbs } from "@/shared/layout/AppBreadcrumbs";
import type { BreadcrumbEntry } from "@/shared/layout/AppBreadcrumbs";
import { UserMenu } from "@/shared/layout/UserMenu";
import { ThemeToggle } from "@/shared/theme/ThemeToggle";
import { Button } from "@/shared/ui/button";
import { Kbd } from "@/shared/ui/kbd";
import { Separator } from "@/shared/ui/separator";
import { SidebarTrigger } from "@/shared/ui/sidebar";

interface AppHeaderProps {
  user: CurrentUser | null;
  breadcrumbs: readonly BreadcrumbEntry[];
  /** Shown before the command palette button while a user is signed in (the notification bell). */
  actions?: ReactNode;
  onNavigate: ((href: string) => void) | undefined;
  onOpenCommandPalette: () => void;
  onSignIn: (() => void) | undefined;
  onSignOut: (() => void) | undefined;
  onStartTour?: (() => void) | undefined;
  switchPersonas?: readonly DemoPersonaProfile[] | undefined;
  onSwitchPersona?: ((persona: DemoPersonaKey) => void) | undefined;
}

/** True on Apple platforms, where the palette's shortcut is ⌘K rather than Ctrl+K. */
function isApplePlatform(): boolean {
  return /Mac|iPhone|iPad/.test(navigator.userAgent);
}

/** The header (banner landmark): sidebar toggle, breadcrumbs, the app's header actions (the
 * notification bell), the command palette button and the user menu. */
export function AppHeader({
  user,
  breadcrumbs,
  actions,
  onNavigate,
  onOpenCommandPalette,
  onSignIn,
  onSignOut,
  onStartTour,
  switchPersonas,
  onSwitchPersona,
}: AppHeaderProps) {
  return (
    <header className="sticky top-0 z-10 flex h-(--header-height) shrink-0 items-center gap-2 border-b bg-background px-4">
      {user !== null && (
        <>
          <SidebarTrigger className="-ml-1" />
          <Separator
            orientation="vertical"
            className="mr-1 data-vertical:h-4 data-vertical:self-center"
          />
        </>
      )}
      {user === null ? (
        <span className="font-semibold">CareBridge</span>
      ) : (
        <AppBreadcrumbs items={breadcrumbs} onNavigate={onNavigate} />
      )}
      <div className="ml-auto flex items-center gap-2">
        {user === null ? (
          <>
            <ThemeToggle />
            {onSignIn !== undefined && (
              <Button size="sm" onClick={onSignIn}>
                <LogInIcon aria-hidden="true" />
                Sign in
              </Button>
            )}
          </>
        ) : (
          <>
            {actions}
            <Button
              variant="outline"
              size="sm"
              className="text-muted-foreground"
              onClick={onOpenCommandPalette}
              aria-keyshortcuts="Meta+K Control+K"
              data-tour="command-palette"
            >
              <SearchIcon aria-hidden="true" />
              <span className="hidden md:inline">Go to…</span>
              <span className="sr-only md:hidden">
                Open the command palette
              </span>
              <Kbd aria-hidden="true" className="hidden md:inline-flex">
                {isApplePlatform() ? "⌘K" : "Ctrl K"}
              </Kbd>
            </Button>
            <UserMenu
              user={user}
              onSignOut={onSignOut}
              onStartTour={onStartTour}
              switchPersonas={switchPersonas}
              onSwitchPersona={onSwitchPersona}
            />
          </>
        )}
      </div>
    </header>
  );
}
