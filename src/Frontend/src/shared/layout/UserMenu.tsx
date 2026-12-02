import { ChevronsUpDownIcon, LogOutIcon } from "lucide-react";
import { describeRoles } from "@/shared/auth/permissions";
import type { CurrentUser } from "@/shared/auth/types";
import { initials } from "@/shared/lib/initials";
import { ThemeRadioItems } from "@/shared/theme/ThemeToggle";
import { Avatar, AvatarFallback } from "@/shared/ui/avatar";
import { Button } from "@/shared/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/shared/ui/dropdown-menu";

interface UserMenuProps {
  user: CurrentUser;
  /** Signs the user out (the BFF's logout endpoint, #54). Without it the menu has no sign-out item. */
  onSignOut?: () => void;
}

/** The header's user menu: who is signed in and in which role, the theme choice, and sign-out. */
export function UserMenu({ user, onSignOut }: UserMenuProps) {
  const roles = describeRoles(user);
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" className="h-9 gap-2 px-1.5">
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
      <DropdownMenuContent align="end" className="min-w-56">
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
