import { cn } from "cn";
import { Skeleton } from "@/shared/ui/skeleton";

interface LoadingSkeletonProps {
  /** The shape of the content that is loading: a list of rows, a table, or a grid of cards. */
  variant?: "list" | "table" | "cards";
  /** How many rows (or cards) to draw. */
  rows?: number;
  /** What screen readers announce. */
  label?: string;
  className?: string;
}

/**
 * A placeholder in the shape of the content that is loading, so the layout does not jump when it arrives. Screen
 * readers hear `label` once (a polite status), not the placeholder shapes.
 */
export function LoadingSkeleton({
  variant = "list",
  rows = 3,
  label = "Loading…",
  className,
}: LoadingSkeletonProps) {
  const keys = Array.from({ length: rows }, (_, index) => index);
  return (
    <div
      role="status"
      aria-live="polite"
      data-slot="loading-skeleton"
      className={cn("w-full", className)}
    >
      <span className="sr-only">{label}</span>
      <div aria-hidden="true">
        {variant === "list" && (
          <ul className="flex flex-col gap-3">
            {keys.map((key) => (
              <li key={key} className="flex items-center gap-3">
                <Skeleton className="size-9 rounded-full" />
                <div className="flex flex-1 flex-col gap-2">
                  <Skeleton className="h-4 w-2/5" />
                  <Skeleton className="h-3 w-3/5" />
                </div>
              </li>
            ))}
          </ul>
        )}
        {variant === "table" && (
          <div className="flex flex-col gap-2">
            <Skeleton className="h-8 w-full" />
            {keys.map((key) => (
              <div key={key} className="grid grid-cols-4 gap-4">
                <Skeleton className="h-5" />
                <Skeleton className="h-5" />
                <Skeleton className="h-5" />
                <Skeleton className="h-5" />
              </div>
            ))}
          </div>
        )}
        {variant === "cards" && (
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {keys.map((key) => (
              <div
                key={key}
                className="flex flex-col gap-3 rounded-xl border p-4"
              >
                <Skeleton className="h-4 w-1/2" />
                <Skeleton className="h-8 w-1/3" />
                <Skeleton className="h-3 w-4/5" />
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
