import type { ReactNode } from "react";
import { CaseStatusBadge } from "@/features/care-management/components/CaseStatusBadge";
import { formatCalendarDate } from "@/features/care-management/components/format";
import type { CaseResponse } from "@/shared/api/generated/care-management";

function Fact({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-0.5">
      <dt className="text-muted-foreground">{term}</dt>
      <dd>{children}</dd>
    </div>
  );
}

/**
 * The header of a case, above its tabs: the patient reference as the page's heading, the case's status, and the facts
 * every tab is read against (the primary diagnosis, the discharge date and the care plan's template).
 */
export function CaseHeader({ caseItem }: { caseItem: CaseResponse }) {
  const plan = caseItem.carePlan;
  return (
    <header className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="text-3xl font-semibold tracking-tight">
          {caseItem.patientRef}
        </h1>
        <CaseStatusBadge status={caseItem.status} />
      </div>
      <dl className="flex flex-wrap gap-x-8 gap-y-2 text-sm">
        <Fact term="Primary diagnosis">
          <span className="font-mono">{caseItem.primaryDiagnosis}</span>
        </Fact>
        <Fact term="Discharged">
          <time dateTime={caseItem.dischargeDate}>
            {formatCalendarDate(caseItem.dischargeDate)}
          </time>
        </Fact>
        <Fact term="Care plan template">
          {plan === null ? (
            "None"
          ) : (
            <>
              <span className="font-mono">{plan.templateCode}</span>, version{" "}
              {plan.templateVersion}
            </>
          )}
        </Fact>
      </dl>
    </header>
  );
}
