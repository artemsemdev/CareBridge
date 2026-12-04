import { cn } from "cn";
import type { LucideIcon } from "lucide-react";
import { useId } from "react";
import type { ReactNode } from "react";

interface KpiCardProps {
  title: string;
  icon: LucideIcon;
  /** The figure, large: a number, or "2 of 6". */
  value: ReactNode;
  /** What the figure counts, under it. */
  description: ReactNode;
  /** Details and links under the description. */
  children?: ReactNode;
  /** Draws attention to the card (open critical alerts): a ring in the critical colour, besides the words. */
  urgent?: boolean;
}

/**
 * One key figure of the dashboard: an `article` named by its heading, with the figure, a line on what it counts
 * and links to the screen that lists those items, filtered. Urgency is a ring and words, never colour alone.
 */
export function KpiCard({
  title,
  icon: Icon,
  value,
  description,
  children,
  urgent = false,
}: KpiCardProps) {
  const id = useId();
  return (
    <article
      aria-labelledby={id}
      data-urgent={urgent || undefined}
      className={cn(
        "flex flex-col gap-2 rounded-xl border bg-card p-4 text-card-foreground",
        urgent && "border-status-critical ring-1 ring-status-critical",
      )}
    >
      <h3
        id={id}
        className="flex items-center gap-2 text-sm font-medium text-muted-foreground"
      >
        <Icon aria-hidden="true" className="size-4" />
        {title}
      </h3>
      <p className="text-3xl font-semibold tracking-tight tabular-nums">
        {value}
      </p>
      <p className="text-sm text-muted-foreground">{description}</p>
      {children}
    </article>
  );
}
