import { cva } from "class-variance-authority";
import type { VariantProps } from "class-variance-authority";
import { cn } from "cn";
import {
  CircleAlertIcon,
  CircleCheckIcon,
  InfoIcon,
  OctagonAlertIcon,
  TriangleAlertIcon,
} from "lucide-react";
import type { ComponentProps } from "react";

/**
 * A badge in one of the status colors (src/app/index.css): the alert severities and success. Critical is a solid fill,
 * the others a tinted surface, so the most urgent item stands out in a list. Each tone also has its own icon, so the
 * meaning never depends on color alone (WCAG 1.4.1).
 */
const statusBadgeVariants = cva(
  "inline-flex h-5 w-fit shrink-0 items-center gap-1 rounded-4xl border px-2 py-0.5 text-xs font-medium whitespace-nowrap [&>svg]:size-3 [&>svg]:shrink-0",
  {
    variants: {
      tone: {
        critical:
          "border-transparent bg-status-critical text-status-critical-foreground",
        high: "border-status-high/40 bg-status-high-muted text-status-high",
        medium:
          "border-status-medium/40 bg-status-medium-muted text-status-medium",
        info: "border-status-info/40 bg-status-info-muted text-status-info",
        success:
          "border-status-success/40 bg-status-success-muted text-status-success",
      },
    },
  },
);

export type StatusTone = NonNullable<
  VariantProps<typeof statusBadgeVariants>["tone"]
>;

const toneIcons = {
  critical: OctagonAlertIcon,
  high: TriangleAlertIcon,
  medium: CircleAlertIcon,
  info: InfoIcon,
  success: CircleCheckIcon,
} satisfies Record<StatusTone, unknown>;

export function StatusBadge({
  tone,
  className,
  children,
  ...props
}: ComponentProps<"span"> & { tone: StatusTone }) {
  const Icon = toneIcons[tone];
  return (
    <span
      data-slot="status-badge"
      data-tone={tone}
      className={cn(statusBadgeVariants({ tone }), className)}
      {...props}
    >
      <Icon aria-hidden="true" />
      {children}
    </span>
  );
}

/** The alert severities of the domain model (docs/product/domain-overview.md). */
export type Severity = "critical" | "high" | "medium" | "informational";

const severities: Record<Severity, { tone: StatusTone; label: string }> = {
  critical: { tone: "critical", label: "Critical" },
  high: { tone: "high", label: "High" },
  medium: { tone: "medium", label: "Medium" },
  informational: { tone: "info", label: "Informational" },
};

/** An alert's severity as a badge: "Critical", "High", "Medium" or "Informational". */
export function SeverityBadge({
  severity,
  ...props
}: Omit<ComponentProps<"span">, "children"> & { severity: Severity }) {
  const { tone, label } = severities[severity];
  return (
    <StatusBadge tone={tone} {...props}>
      {label}
    </StatusBadge>
  );
}
