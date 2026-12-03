import { TriangleAlertIcon, XIcon } from "lucide-react";
import { formatReadingTime } from "@/features/monitoring/components/format";
import {
  describeBand,
  formatValue,
  severityLabels,
  toNumber,
} from "@/features/monitoring/components/grading";
import type { ReadingGrade } from "@/features/monitoring/components/grading";
import { ReadingGradeLabel } from "@/features/monitoring/components/ReadingGradeLabel";
import type { ObservationResponse } from "@/shared/api/generated/monitoring";
import {
  Alert,
  AlertAction,
  AlertDescription,
  AlertTitle,
} from "@/shared/ui/alert";
import { Button } from "@/shared/ui/button";

interface AbnormalReadingNoticeProps {
  /** The reading the API recorded. */
  observation: ObservationResponse;
  /** Its grade against the type's bands. */
  grade: ReadingGrade;
  onDismiss: () => void;
}

/**
 * Shown at once when the reading just recorded falls in a threshold band: which reading, its severity and band in
 * words, and the band's limit. A status (polite), not an alert: it confirms what the user just did. It stays until
 * it is dismissed or the next reading is recorded.
 */
export function AbnormalReadingNotice({
  observation,
  grade,
  onDismiss,
}: AbnormalReadingNoticeProps) {
  const value = `${formatValue(toNumber(observation.value))} ${observation.unit}`;
  return (
    <Alert role="status" className="border-status-high/40">
      <TriangleAlertIcon aria-hidden="true" className="text-status-high" />
      <AlertTitle>
        Abnormal reading: {severityLabels[grade.severity].toLowerCase()}
      </AlertTitle>
      <AlertDescription className="flex flex-col gap-2">
        <p>
          {observation.display} {value} on{" "}
          {formatReadingTime(observation.effectiveAt)} is{" "}
          {describeBand(grade.band, observation.unit)}.
        </p>
        <ReadingGradeLabel grade={grade} graded />
      </AlertDescription>
      <AlertAction>
        <Button variant="ghost" size="icon-sm" onClick={onDismiss}>
          <XIcon aria-hidden="true" />
          <span className="sr-only">Dismiss</span>
        </Button>
      </AlertAction>
    </Alert>
  );
}
