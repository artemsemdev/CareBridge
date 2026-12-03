import { cn } from "cn";
import { severityFills } from "@/features/monitoring/components/severity-styles";
import type { Severity } from "@/shared/api/generated/monitoring";

interface ReadingMarkProps {
  x: number;
  y: number;
  /** The reading's severity, or `null` for a normal reading. */
  severity: Severity | null;
  className?: string;
}

/**
 * The mark of one reading on a chart. Colour is never the only signal (WCAG 1.4.1): each severity has its own shape
 * as well as its own colour, and the legend names them. A normal reading is a small dot; an abnormal one is larger,
 * with an outline in the background colour so it stands out on the shaded bands: a downward triangle for low, an
 * upward triangle for medium, a diamond for high and a square for critical.
 */
export function ReadingMark({ x, y, severity, className }: ReadingMarkProps) {
  if (severity === null) {
    return (
      <circle
        cx={x}
        cy={y}
        r={3.5}
        data-severity="normal"
        className={cn("fill-chart-1", className)}
      />
    );
  }
  const common = {
    "data-severity": severity,
    className: cn(
      "stroke-background stroke-[1.5]",
      severityFills[severity],
      className,
    ),
  };
  switch (severity) {
    case "low": {
      return (
        <polygon
          points={`${p(x - 6, y - 5)} ${p(x + 6, y - 5)} ${p(x, y + 6)}`}
          {...common}
        />
      );
    }
    case "medium": {
      return (
        <polygon
          points={`${p(x - 6, y + 5)} ${p(x + 6, y + 5)} ${p(x, y - 6)}`}
          {...common}
        />
      );
    }
    case "high": {
      return (
        <polygon
          points={`${p(x, y - 7)} ${p(x + 7, y)} ${p(x, y + 7)} ${p(x - 7, y)}`}
          {...common}
        />
      );
    }
    case "critical": {
      return (
        <rect x={x - 5.5} y={y - 5.5} width={11} height={11} {...common} />
      );
    }
  }
}

/** A point of a `points` attribute, rounded to a tenth (the chart's resolution). */
function p(x: number, y: number): string {
  return `${x.toFixed(1)},${y.toFixed(1)}`;
}

/** A reading's mark on its own, as the legend and the table show it next to its label. */
export function ReadingMarkIcon({ severity }: { severity: Severity | null }) {
  return (
    <svg
      viewBox="0 0 16 16"
      aria-hidden="true"
      className="size-4 shrink-0 overflow-visible"
    >
      <ReadingMark x={8} y={8} severity={severity} />
    </svg>
  );
}
