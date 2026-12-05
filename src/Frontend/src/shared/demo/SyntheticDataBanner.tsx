import { FlaskConicalIcon } from "lucide-react";
import { formatResetTime } from "@/shared/demo/format";

interface SyntheticDataBannerProps {
  /**
   * When the demo data was last reset (ISO 8601, from `GET /bff/demo/status`, #99). `null` or absent: unknown, the
   * banner shows without it.
   */
  lastResetAt?: string | null;
}

/**
 * The persistent notice at the top of every page (#100): all data is synthetic and CareBridge is not a medical device,
 * with the time the demo data was last reset when the BFF reports one. It cannot be dismissed. A named region, so a
 * screen reader user can find it, and `data-tour`, so the product tour can point at it.
 */
export function SyntheticDataBanner({ lastResetAt }: SyntheticDataBannerProps) {
  const resetAt =
    lastResetAt !== undefined &&
    lastResetAt !== null &&
    !Number.isNaN(Date.parse(lastResetAt))
      ? lastResetAt
      : null;
  return (
    <section
      aria-label="Synthetic data notice"
      data-tour="synthetic-banner"
      className="flex flex-wrap items-center gap-x-3 gap-y-0.5 border-b bg-muted px-4 py-1.5 text-xs text-foreground"
    >
      <span className="flex items-center gap-1.5 font-medium">
        <FlaskConicalIcon aria-hidden="true" className="size-3.5" />
        Synthetic data — not a medical device
      </span>
      {resetAt !== null && (
        <span>
          Demo data last reset{" "}
          <time dateTime={resetAt}>{formatResetTime(resetAt)}</time>
        </span>
      )}
    </section>
  );
}
