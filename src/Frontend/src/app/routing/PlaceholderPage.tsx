import { ConstructionIcon } from "lucide-react";
import { EmptyState } from "@/shared/states/EmptyState";

interface PlaceholderPageProps {
  /** The screen's name, as in the navigation: the page's heading. */
  title: string;
  /** What the screen will do and the milestone that builds it. */
  description: string;
}

/**
 * A screen that is routed and guarded but not built yet: Appointments (the schedule across cases) and Configuration.
 * Its description says what is missing and, where it exists, where to do it instead.
 */
export function PlaceholderPage({ title, description }: PlaceholderPageProps) {
  return (
    <div className="mx-auto flex w-full max-w-3xl flex-col gap-6">
      <h1 className="text-3xl font-semibold tracking-tight">{title}</h1>
      <EmptyState
        icon={ConstructionIcon}
        title="Not built yet"
        description={description}
      />
    </div>
  );
}
