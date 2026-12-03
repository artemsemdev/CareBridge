import { KeyDates } from "@/features/care-management/overview/KeyDates";
import { PlanProgressCard } from "@/features/care-management/overview/PlanProgressCard";
import type { CaseResponse } from "@/shared/api/generated/care-management";

interface OverviewTabProps {
  caseItem: CaseResponse;
  /** Today's date (`yyyy-MM-dd`, UTC). */
  today: string;
  /** Opens the Care plan tab. */
  onOpenCarePlan: () => void;
}

/** The Overview tab of a case: its key dates next to the progress of its care plan. */
export function OverviewTab({
  caseItem,
  today,
  onOpenCarePlan,
}: OverviewTabProps) {
  return (
    <div className="grid gap-4 md:grid-cols-2">
      <KeyDates caseItem={caseItem} />
      <PlanProgressCard
        plan={caseItem.carePlan}
        today={today}
        onOpenCarePlan={onOpenCarePlan}
      />
    </div>
  );
}
