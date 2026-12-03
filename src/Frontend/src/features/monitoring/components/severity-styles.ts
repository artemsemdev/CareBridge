import type { Severity } from "@/shared/api/generated/monitoring";

/** The fill of each severity's mark and band (the `status-*` tokens). Static class names, so Tailwind finds them. */
export const severityFills: Record<Severity, string> = {
  low: "fill-status-info",
  medium: "fill-status-medium",
  high: "fill-status-high",
  critical: "fill-status-critical",
};

export const severityBandFills: Record<Severity, string> = {
  low: "fill-status-info-muted",
  medium: "fill-status-medium-muted",
  high: "fill-status-high-muted",
  critical: "fill-status-critical-muted",
};

export const severityStrokes: Record<Severity, string> = {
  low: "stroke-status-info",
  medium: "stroke-status-medium",
  high: "stroke-status-high",
  critical: "stroke-status-critical",
};
