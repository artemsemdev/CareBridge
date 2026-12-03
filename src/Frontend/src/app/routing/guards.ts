import type { ParsedLocation } from "@tanstack/react-router";
import { hasPermission } from "@/shared/auth/permissions";
import { redirectToLogin } from "@/shared/auth/session";
import type { Session } from "@/shared/auth/session";
import type { CurrentUser } from "@/shared/auth/types";
import { navigation } from "@/shared/layout/navigation";
import type { NavItem, NavItemId } from "@/shared/layout/navigation";

/**
 * Thrown by a guard for an anonymous visitor, after it has started the sign-in. The route's error component shows a
 * "redirecting" status until the browser leaves the page.
 */
export class SignInRequiredError extends Error {
  override readonly name: string = "SignInRequiredError";

  constructor() {
    super("Sign in to open this page.");
  }
}

/** Thrown by a guard when the signed-in user lacks the permission a screen needs. Rendered as the 403 page. */
export class ForbiddenError extends Error {
  override readonly name: string = "ForbiddenError";

  /** The screen the user tried to open, as the navigation names it ("Audit log"). */
  readonly screen: string;

  constructor(screen: string) {
    super(`You do not have access to ${screen}.`);
    this.screen = screen;
  }
}

/** The local URL of a location, path and query, for the sign-in to come back to: `/cases?status=active&patientRef=PT-9000`. */
export function returnUrlOf(
  location: Pick<ParsedLocation, "pathname" | "searchStr">,
): string {
  return `${location.pathname}${location.searchStr}`;
}

/** The part of `beforeLoad`'s options a guard reads. */
export interface GuardOptions {
  context: { session: Session };
  location: ParsedLocation;
  /** True when the router loads the route ahead of a navigation (preloading), not for a navigation. */
  preload: boolean;
}

/**
 * The guard of every route that needs a signed-in user. For an anonymous visitor it starts the sign-in, a full
 * browser navigation to `/bff/login?returnUrl=<path and query>`, and stops the route (a preload only stops). For a
 * signed-in user it adds the non-null `user` to the context of the route and its children.
 */
export function requireSignedIn({ context, location, preload }: GuardOptions): {
  user: CurrentUser;
} {
  if (context.session === null) {
    if (!preload) {
      redirectToLogin(returnUrlOf(location));
    }
    throw new SignInRequiredError();
  }
  return { user: context.session };
}

function navItem(id: NavItemId): NavItem {
  const item = navigation.find((entry) => entry.id === id);
  if (item === undefined) {
    throw new Error(`The navigation has no item "${id}".`);
  }
  return item;
}

/**
 * The guard of a top-level screen: a signed-in user (`requireSignedIn`) who holds the permission the screen's
 * navigation item needs (src/shared/layout/navigation.ts), or the 403 page. A screen and its link therefore always
 * need the same permission. Use it as the route's `beforeLoad`:
 *
 * ```ts
 * beforeLoad: (options) => requireNavAccess("cases", options),
 * ```
 */
export function requireNavAccess(
  id: NavItemId,
  options: GuardOptions,
): { user: CurrentUser } {
  const { user } = requireSignedIn(options);
  const item = navItem(id);
  if (item.permission !== null && !hasPermission(user, item.permission)) {
    throw new ForbiddenError(item.label);
  }
  return { user };
}
