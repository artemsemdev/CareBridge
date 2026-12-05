import { ClipboardListIcon } from "lucide-react";
import { EmptyState } from "@/shared/states/EmptyState";

/** The Care plan tab of a case without a care plan, in place of the plan: it has no milestones to show. */
export function NoCarePlan() {
  return (
    <EmptyState
      icon={ClipboardListIcon}
      title="No care plan"
      description="This case has no care plan, so it has no milestones."
    />
  );
}
