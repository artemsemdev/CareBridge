import { cn } from "cn";
import type { MilestoneCounts } from "@/features/care-management/components/milestones";

function percent(part: number, total: number): number {
  return total === 0 ? 0 : (part / total) * 100;
}

/**
 * How far a care plan has come: a progress bar of the resolved milestones (completed, skipped and missed, in their
 * own colors) and the count per status in words, so the bar is never the only way to read it. The bar is a
 * `progressbar` whose value is the number of resolved milestones.
 */
export function CarePlanProgress({
  counts,
  className,
}: {
  counts: MilestoneCounts;
  className?: string;
}) {
  const { total, resolved } = counts;
  const summary = `${String(resolved)} of ${String(total)} milestones resolved`;
  const segments = [
    { key: "completed", value: counts.completed, color: "bg-status-success" },
    { key: "skipped", value: counts.skipped, color: "bg-muted-foreground/60" },
    { key: "missed", value: counts.missed, color: "bg-status-critical" },
  ];
  const legend = [
    { label: "Completed", value: counts.completed },
    { label: "Skipped", value: counts.skipped },
    { label: "Missed", value: counts.missed },
    { label: "Due", value: counts.due },
    { label: "Upcoming", value: counts.pending },
  ];

  return (
    <div className={cn("flex flex-col gap-2", className)}>
      <p className="text-sm font-medium">{summary}</p>
      <div
        role="progressbar"
        aria-label="Care plan progress"
        aria-valuemin={0}
        aria-valuemax={total}
        aria-valuenow={resolved}
        aria-valuetext={summary}
        className="flex h-2 w-full overflow-hidden rounded-full bg-muted"
      >
        {segments.map(({ key, value, color }) =>
          value === 0 ? null : (
            <div
              key={key}
              className={cn("h-full", color)}
              style={{ width: `${String(percent(value, total))}%` }}
            />
          ),
        )}
      </div>
      <ul
        aria-label="Milestones by status"
        className="flex flex-wrap gap-x-4 gap-y-1 text-sm text-muted-foreground"
      >
        {legend.map(({ label, value }) => (
          <li key={label}>
            {label}{" "}
            <span className="font-medium text-foreground tabular-nums">
              {value}
            </span>
          </li>
        ))}
      </ul>
    </div>
  );
}
