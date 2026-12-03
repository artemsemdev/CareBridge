import { CaseStatusActions } from "@/features/care-management/overview/CaseStatusActions";
import { KeyDates } from "@/features/care-management/overview/KeyDates";
import { PlanProgressCard } from "@/features/care-management/overview/PlanProgressCard";
import type { CaseResponse } from "@/shared/api/generated/care-management";

interface OverviewTabProps {
  caseItem: CaseResponse;
  /** The case's ETag as read, for its status changes. */
  etag: string | null;
  /** The user may change the case's status (`cases.write`, care coordinators). */
  canChangeStatus: boolean;
  /** Today's date (`yyyy-MM-dd`, UTC). */
  today: string;
  /** Opens the Care plan tab. */
  onOpenCarePlan: () => void;
}

/**
 * The Overview tab of a case: its status changes for a user who may make them, then its key dates next to the
 * progress of its care plan.
 */
export function OverviewTab({
  caseItem,
  etag,
  canChangeStatus,
  today,
  onOpenCarePlan,
}: OverviewTabProps) {
  return (
    <div className="flex flex-col gap-4">
      {canChangeStatus && <CaseStatusActions caseItem={caseItem} etag={etag} />}
      <div className="grid gap-4 md:grid-cols-2">
        <KeyDates caseItem={caseItem} />
        <PlanProgressCard
          plan={caseItem.carePlan}
          today={today}
          onOpenCarePlan={onOpenCarePlan}
        />
      </div>
    </div>
  );
}
