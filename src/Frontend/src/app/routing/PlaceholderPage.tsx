import { InfoIcon } from "lucide-react";
import type { ReactNode } from "react";
import { EmptyState } from "@/shared/states/EmptyState";

interface PlaceholderPageProps {
  /** The screen's name, as in the navigation: the page's heading. */
  title: string;
  /** What the screen does not offer, as the empty state's title. */
  summary: string;
  /** Where to do it instead, if anywhere. */
  description: string;
  /** A way there, usually a link. */
  action?: ReactNode;
}

/**
 * A screen that is routed and guarded but has no content of its own: Appointments (each case's appointments are on its
 * Appointments tab) and Configuration. It says so plainly, and where the work happens instead.
 */
export function PlaceholderPage({
  title,
  summary,
  description,
  action,
}: PlaceholderPageProps) {
  return (
    <div className="mx-auto flex w-full max-w-3xl flex-col gap-6">
      <h1 className="text-3xl font-semibold tracking-tight">{title}</h1>
      <EmptyState
        icon={InfoIcon}
        title={summary}
        description={description}
        action={action}
      />
    </div>
  );
}
