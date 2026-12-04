import type { ReactNode } from "react";
import type { DashboardSection } from "@/features/insights/dashboard/section";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";

interface SectionStateProps<Data> {
  section: DashboardSection<Data>;
  /** What the placeholder says while the section loads: "Loading the key figures…". */
  loadingLabel: string;
  variant?: "cards" | "table";
  children: (data: Data) => ReactNode;
}

/** One part of the dashboard in its state: a placeholder, the problem with "Try again", or the part itself. */
export function SectionState<Data>({
  section,
  loadingLabel,
  variant = "table",
  children,
}: SectionStateProps<Data>) {
  if (section.status === "pending") {
    return (
      <LoadingSkeleton
        variant={variant}
        rows={variant === "cards" ? 6 : 4}
        label={loadingLabel}
      />
    );
  }
  if (section.status === "error") {
    return (
      <ProblemDetailsAlert
        problem={toProblemDetails(section.error)}
        action={
          <Button variant="outline" size="sm" onClick={section.retry}>
            Try again
          </Button>
        }
      />
    );
  }
  return children(section.data);
}
