import { ForbiddenError, SignInRequiredError } from "@/app/routing/guards";

/** The app's name, the last part of every page title. */
export const appName = "CareBridge";

/** What the matched routes say about the page shown, enough to title it. */
export interface PageTitleInput {
  /** The breadcrumb labels of the matched routes, outermost first (`["Cases", "Case"]`). */
  breadcrumbs: readonly string[];
  /** No route matches the address: the 404 page. */
  notFound: boolean;
  /** The error a matched route's guard, loader or component threw, if any. */
  error: unknown;
}

/**
 * The page's title (WCAG 2.4.2): the page first, then where it sits, then the app, so a screen reader's window list
 * and the browser's tabs tell the screens apart ("Case · Cases · CareBridge"). The 403, 404 and error pages say what
 * they are instead of naming the screen they replace.
 */
export function pageTitle({
  breadcrumbs,
  notFound,
  error,
}: PageTitleInput): string {
  const parts = notFound
    ? ["Page not found"]
    : error instanceof ForbiddenError
      ? ["Access denied"]
      : error instanceof SignInRequiredError
        ? ["Signing in"]
        : error !== undefined
          ? ["Something went wrong"]
          : [...breadcrumbs].reverse();
  return [...parts, appName].join(" · ");
}
