import { useId } from "react";
import { CaseStatusBadge } from "@/features/care-management/components/CaseStatusBadge";
import { formatCalendarDate } from "@/features/care-management/components/format";
import type {
  CarePlanStatus,
  CaseResponse,
} from "@/shared/api/generated/care-management";
import {
  Card,
  CardContent,
  CardDescription,
  CardHeader,
  CardTitle,
} from "@/shared/ui/card";

const carePlanStatusLabels: Record<CarePlanStatus, string> = {
  draft: "Draft",
  active: "Active",
  completed: "Completed",
  canceled: "Canceled",
};

/**
 * MINIMAL (#66): the case header and a summary of its care plan, enough to see the result of an intake. The case
 * detail page of #67 replaces it with the full view (milestones, transitions, history).
 */
export function CaseSummary({ caseItem }: { caseItem: CaseResponse }) {
  const plan = caseItem.carePlan;
  const planTitleId = useId();
  return (
    <div className="flex flex-col gap-6">
      <header className="flex flex-col gap-2">
        <div className="flex flex-wrap items-center gap-3">
          <h1 className="text-3xl font-semibold tracking-tight">
            {caseItem.patientRef}
          </h1>
          <CaseStatusBadge status={caseItem.status} />
        </div>
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
          <dt className="text-muted-foreground">Primary diagnosis</dt>
          <dd className="font-mono">{caseItem.primaryDiagnosis}</dd>
          <dt className="text-muted-foreground">Discharged</dt>
          <dd>
            <time dateTime={caseItem.dischargeDate}>
              {formatCalendarDate(caseItem.dischargeDate)}
            </time>
          </dd>
        </dl>
      </header>

      <section aria-labelledby={planTitleId}>
        <Card>
          <CardHeader>
            <CardTitle>
              <h2 id={planTitleId}>Care plan</h2>
            </CardTitle>
            <CardDescription>
              {plan === null
                ? "This case has no care plan."
                : "Selected from the case's primary diagnosis at intake."}
            </CardDescription>
          </CardHeader>
          {plan !== null && (
            <CardContent>
              <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
                <dt className="text-muted-foreground">Template</dt>
                <dd>
                  <span className="font-mono">{plan.templateCode}</span>,
                  version {plan.templateVersion}
                </dd>
                <dt className="text-muted-foreground">Plan status</dt>
                <dd>{carePlanStatusLabels[plan.status]}</dd>
                <dt className="text-muted-foreground">Milestones</dt>
                <dd>{plan.milestones.length}</dd>
              </dl>
            </CardContent>
          )}
        </Card>
      </section>
    </div>
  );
}
