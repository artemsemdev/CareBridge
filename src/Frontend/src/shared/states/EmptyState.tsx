import type { LucideIcon } from "lucide-react";
import type { ReactNode } from "react";
import {
  Empty,
  EmptyContent,
  EmptyDescription,
  EmptyHeader,
  EmptyMedia,
  EmptyTitle,
} from "@/shared/ui/empty";

interface EmptyStateProps {
  icon?: LucideIcon;
  title: string;
  description?: ReactNode;
  /** A next step, usually a button ("Create a case"). */
  action?: ReactNode;
  /** The heading level of the title in the page outline (default 2; 1 when the empty state is the whole page). */
  headingLevel?: 1 | 2 | 3 | 4;
  className?: string;
}

/** What a list or screen shows when it has nothing to show yet: what is missing, why, and what to do next. */
export function EmptyState({
  icon: Icon,
  title,
  description,
  action,
  headingLevel = 2,
  className,
}: EmptyStateProps) {
  const Heading = `h${String(headingLevel)}` as "h1" | "h2" | "h3" | "h4";
  return (
    <Empty className={className}>
      <EmptyHeader>
        {Icon !== undefined && (
          <EmptyMedia variant="icon">
            <Icon aria-hidden="true" />
          </EmptyMedia>
        )}
        <EmptyTitle>
          <Heading className="text-base">{title}</Heading>
        </EmptyTitle>
        {description !== undefined && (
          <EmptyDescription>{description}</EmptyDescription>
        )}
      </EmptyHeader>
      {action !== undefined && <EmptyContent>{action}</EmptyContent>}
    </Empty>
  );
}
