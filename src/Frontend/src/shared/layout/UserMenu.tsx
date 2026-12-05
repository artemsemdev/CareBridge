import {
  ChevronsUpDownIcon,
  LogOutIcon,
  MapIcon,
  UserRoundIcon,
} from "lucide-react";
import { useRef } from "react";
import { describeRoles } from "@/shared/auth/permissions";
import type { CurrentUser } from "@/shared/auth/types";
import type {
  DemoPersonaKey,
  DemoPersonaProfile,
} from "@/shared/demo/persona-profiles";
import { initials } from "@/shared/lib/initials";
import { ThemeRadioItems } from "@/shared/theme/ThemeToggle";
import { Avatar, AvatarFallback } from "@/shared/ui/avatar";
import { Button } from "@/shared/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuGroup,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/shared/ui/dropdown-menu";

interface UserMenuProps {
  user: CurrentUser;
  /** Signs the user out (the BFF's logout endpoint, #54). Without it the menu has no sign-out item. */
  onSignOut?: () => void;
  /** Starts the product tour (#100). Without it the menu has no tour item. */
  onStartTour?: (() => void) | undefined;
  /** The demo personas to switch to (#100); none outside a demo. */
  switchPersonas?: readonly DemoPersonaProfile[] | undefined;
  /** Signs out and in again as the persona (#100). */
  onSwitchPersona?: ((persona: DemoPersonaKey) => void) | undefined;
}

/**
 * The header's user menu: who is signed in and in which role, the theme choice, the product tour, the demo's persona
 * switcher, and sign-out.
 */
export function UserMenu({
  user,
  onSignOut,
  onStartTour,
  switchPersonas = [],
  onSwitchPersona,
}: UserMenuProps) {
  const roles = describeRoles(user);
  // The tour starts once the menu has closed, so the focus goes into the tour instead of back to the menu's button.
  const tourRequested = useRef(false);
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button
          variant="ghost"
          className="h-9 gap-2 px-1.5"
          data-tour="user-menu"
        >
          <Avatar className="size-7" aria-hidden="true">
            <AvatarFallback className="bg-primary text-xs text-primary-foreground">
              {initials(user.name)}
            </AvatarFallback>
          </Avatar>
          {/* The button's accessible name is the name and role ("Cora Care coordinator"), on small screens too,
              where they are visually hidden. */}
          <span className="sr-only flex-col items-start text-left leading-tight sm:not-sr-only sm:flex">
            <span className="text-sm font-medium">{user.name}</span>{" "}
            <span className="text-xs text-muted-foreground">{roles}</span>
          </span>
          <ChevronsUpDownIcon
            aria-hidden="true"
            className="text-muted-foreground"
          />
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent
        align="end"
        className="min-w-56"
        onCloseAutoFocus={(event) => {
          if (tourRequested.current) {
            tourRequested.current = false;
            event.preventDefault();
            onStartTour?.();
          }
        }}
      >
        <DropdownMenuLabel className="flex flex-col">
          <span className="text-sm font-medium text-foreground">
            {user.name}
          </span>
          <span className="text-xs font-normal text-muted-foreground">
            {roles}
          </span>
        </DropdownMenuLabel>
        <DropdownMenuSeparator />
        <DropdownMenuLabel>Theme</DropdownMenuLabel>
        <ThemeRadioItems />
        {onStartTour !== undefined && (
          <>
            <DropdownMenuSeparator />
            <DropdownMenuItem
              onSelect={() => {
                tourRequested.current = true;
              }}
            >
              <MapIcon aria-hidden="true" />
              Take the product tour
            </DropdownMenuItem>
          </>
        )}
        {onSwitchPersona !== undefined && switchPersonas.length > 0 && (
          <>
            <DropdownMenuSeparator />
            <DropdownMenuGroup aria-label="Switch persona">
              <DropdownMenuLabel>Switch persona</DropdownMenuLabel>
              {switchPersonas.map((persona) => (
                <DropdownMenuItem
                  key={persona.key}
                  onSelect={() => {
                    onSwitchPersona(persona.key);
                  }}
                >
                  <UserRoundIcon aria-hidden="true" />
                  <span>
                    {persona.name}{" "}
                    <span className="text-muted-foreground">
                      ({persona.roleLabel})
                    </span>
                  </span>
                </DropdownMenuItem>
              ))}
            </DropdownMenuGroup>
          </>
        )}
        {onSignOut !== undefined && (
          <>
            <DropdownMenuSeparator />
            <DropdownMenuItem onSelect={onSignOut}>
              <LogOutIcon aria-hidden="true" />
              Sign out
            </DropdownMenuItem>
          </>
        )}
      </DropdownMenuContent>
    </DropdownMenu>
  );
}
