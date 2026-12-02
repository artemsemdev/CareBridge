import { useQueryErrorResetBoundary } from "@tanstack/react-query";
import { useRouter } from "@tanstack/react-router";
import type { ErrorComponentProps } from "@tanstack/react-router";
import { useEffect } from "react";
import { ForbiddenError, SignInRequiredError } from "@/app/routing/guards";
import { ForbiddenPage } from "@/app/routing/ForbiddenPage";
import { ErrorFallback } from "@/shared/states/ErrorBoundary";

/**
 * The error component of every route (the router's `defaultErrorComponent`), for errors thrown by a guard, a loader
 * or the route's component:
 *
 * - `ForbiddenError` (a guard, the user lacks the permission): the 403 page;
 * - `SignInRequiredError` (a guard, nobody is signed in): a status while the browser goes to the sign-in;
 * - anything else: #52's problem details (`ErrorFallback`), with "Try again", which runs the route's guards and
 *   loaders again (`router.invalidate()`) and renders it anew.
 */
export function RouteErrorComponent({ error }: ErrorComponentProps) {
  const router = useRouter();
  const queryErrorResetBoundary = useQueryErrorResetBoundary();

  // A query that failed in a component (useSuspenseQuery) must be allowed to fetch again when the route renders again.
  useEffect(() => {
    queryErrorResetBoundary.reset();
  }, [queryErrorResetBoundary]);

  if (error instanceof ForbiddenError) {
    return <ForbiddenPage screen={error.screen} />;
  }
  if (error instanceof SignInRequiredError) {
    return (
      <p role="status" className="p-6 text-center text-muted-foreground">
        Redirecting you to sign in…
      </p>
    );
  }
  return (
    <ErrorFallback
      error={error}
      resetErrorBoundary={() => {
        void router.invalidate();
      }}
    />
  );
}
