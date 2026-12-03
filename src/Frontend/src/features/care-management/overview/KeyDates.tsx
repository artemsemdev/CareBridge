import { useId } from "react";
import type { ReactNode } from "react";
import { caseStatusLabels } from "@/features/care-management/cases/case-list-search";
import { formatCalendarDate } from "@/features/care-management/components/format";
import type {
  CaseOutcome,
  CaseResponse,
} from "@/shared/api/generated/care-management";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/ui/card";

const outcomeLabels: Record<NonNullable<CaseOutcome>, string> = {
  goalsMet: "Goals met",
  patientDeclined: "Patient declined",
  careTransferred: "Care transferred",
  lostToFollowUp: "Lost to follow-up",
  administrativeClosure: "Administrative closure",
};

function DateValue({ value }: { value: string }) {
  return <time dateTime={value}>{formatCalendarDate(value)}</time>;
}

interface Row {
  term: string;
  value: ReactNode;
}

/**
 * The dates of a case, in the order they happen (discharge, intake, plan activation, the current status, the end),
 * and why the case is on hold or how it ended. Dates are shown as UTC calendar days, like the API's.
 */
export function KeyDates({ caseItem }: { caseItem: CaseResponse }) {
  const titleId = useId();
  const status = caseStatusLabels[caseItem.status];
  const activatedAt = caseItem.carePlan?.activatedAt ?? null;
  const rows: Row[] = [
    { term: "Discharged", value: <DateValue value={caseItem.dischargeDate} /> },
    { term: "Case opened", value: <DateValue value={caseItem.openedAt} /> },
    ...(activatedAt === null
      ? []
      : [{ term: "Plan activated", value: <DateValue value={activatedAt} /> }]),
    {
      term: `${status} since`,
      value: <DateValue value={caseItem.statusChangedAt} />,
    },
    ...(caseItem.endedAt === null
      ? []
      : [{ term: "Ended", value: <DateValue value={caseItem.endedAt} /> }]),
    ...(caseItem.holdReason === null
      ? []
      : [{ term: "Hold reason", value: caseItem.holdReason }]),
    ...(caseItem.outcome === null
      ? []
      : [{ term: "Outcome", value: outcomeLabels[caseItem.outcome] }]),
  ];

  return (
    <section aria-labelledby={titleId}>
      <Card className="h-full">
        <CardHeader>
          <CardTitle>
            <h2 id={titleId}>Key dates</h2>
          </CardTitle>
        </CardHeader>
        <CardContent>
          <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
            {rows.map(({ term, value }) => (
              <div key={term} className="contents">
                <dt className="text-muted-foreground">{term}</dt>
                <dd>{value}</dd>
              </div>
            ))}
          </dl>
        </CardContent>
      </Card>
    </section>
  );
}
