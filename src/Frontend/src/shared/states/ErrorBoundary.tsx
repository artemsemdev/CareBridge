import type { ReactNode } from "react";
import { ErrorBoundary as ReactErrorBoundary } from "react-error-boundary";
import type { FallbackProps } from "react-error-boundary";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

/** The fallback of `ErrorBoundary`: the error as problem details, with a button that renders the content again. */
export function ErrorFallback({ error, resetErrorBoundary }: FallbackProps) {
  return (
    <div className="mx-auto w-full max-w-2xl p-6">
      <ProblemDetailsAlert
        problem={toProblemDetails(error)}
        action={
          <Button variant="outline" size="sm" onClick={resetErrorBoundary}>
            Try again
          </Button>
        }
      />
    </div>
  );
}

interface ErrorBoundaryProps {
  children: ReactNode;
  /** Values that, when one changes (for example the route), clear the error and render the content again. */
  resetKeys?: unknown[];
}

/**
 * Catches errors thrown while rendering its children and shows them as problem details instead of an empty page.
 * The shell puts one around the page content, so the navigation stays usable; a screen may add its own around a part
 * that can fail on its own.
 */
export function ErrorBoundary({ children, resetKeys }: ErrorBoundaryProps) {
  return (
    <ReactErrorBoundary FallbackComponent={ErrorFallback} resetKeys={resetKeys}>
      {children}
    </ReactErrorBoundary>
  );
}
