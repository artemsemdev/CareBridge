import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useId, useRef, useState } from "react";
import { toast } from "sonner";
import { recordObservationMutationOptions } from "@/features/monitoring/api/observations";
import {
  formatValue,
  gradeReading,
  toNumber,
} from "@/features/monitoring/components/grading";
import type { ReadingGrade } from "@/features/monitoring/components/grading";
import { AbnormalReadingNotice } from "@/features/monitoring/record/AbnormalReadingNotice";
import type { RecordObservationFormOutput } from "@/features/monitoring/record/record-observation-schema";
import { RecordObservationForm } from "@/features/monitoring/record/RecordObservationForm";
import { SubmissionKey } from "@/shared/api";
import type {
  ObservationResponse,
  ObservationTypeResponse,
  RecordObservationRequest,
} from "@/shared/api/generated/monitoring";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/ui/card";

interface RecordObservationCardProps {
  caseId: string;
  /** The observation catalog. */
  types: readonly ObservationTypeResponse[];
  /** The time the form defaults to and checks against (stories and tests). Default: now. */
  now?: Date;
}

/** The reading just recorded, when it is abnormal. */
interface AbnormalReading {
  observation: ObservationResponse;
  grade: ReadingGrade;
}

/**
 * Records a reading for the case by hand (`observations.record`): the form, the request and what follows it.
 *
 * - Each submission carries an `Idempotency-Key` (`SubmissionKey`): submitting the same reading again after a failure
 *   reuses it, so a retry never stores the reading twice; the next reading gets a new one.
 * - The request is the form's code, value and time, with the type's UCUM unit and `source: "manual"`.
 * - On `201` the case's charts are invalidated and refetched before the form clears (`recordObservationMutationOptions`),
 *   a toast confirms the reading, and a reading in a threshold band gets an inline notice with its severity.
 */
export function RecordObservationCard({
  caseId,
  types,
  now,
}: RecordObservationCardProps) {
  const headingId = useId();
  const queryClient = useQueryClient();
  const record = useMutation(recordObservationMutationOptions(queryClient));
  const submissionKey = useRef<SubmissionKey | null>(null);
  const [abnormal, setAbnormal] = useState<AbnormalReading | null>(null);

  async function submit(reading: RecordObservationFormOutput) {
    setAbnormal(null);
    const type = types.find((candidate) => candidate.code === reading.code);
    if (type === undefined) {
      return;
    }
    const request: RecordObservationRequest = {
      caseId,
      code: reading.code,
      value: reading.value,
      unit: type.unit,
      effectiveAt: reading.effectiveAt,
      source: "manual",
    };
    submissionKey.current ??= new SubmissionKey();
    const observation = await record.mutateAsync({
      request,
      idempotencyKey: submissionKey.current.for(request),
    });
    // The next reading is a new submission, even with the same values.
    submissionKey.current.reset();
    const value = toNumber(observation.value);
    toast.success("Reading recorded", {
      description: `${observation.display}: ${formatValue(value)} ${observation.unit}`,
    });
    const grade = gradeReading(value, type.thresholdRule);
    setAbnormal(grade === null ? null : { observation, grade });
  }

  return (
    <section aria-labelledby={headingId}>
      <Card>
        <CardHeader>
          <CardTitle>
            <h2 id={headingId}>Record a reading</h2>
          </CardTitle>
        </CardHeader>
        <CardContent className="flex flex-col gap-4">
          {abnormal !== null && (
            <AbnormalReadingNotice
              observation={abnormal.observation}
              grade={abnormal.grade}
              onDismiss={() => {
                setAbnormal(null);
              }}
            />
          )}
          <RecordObservationForm types={types} onSubmit={submit} now={now} />
        </CardContent>
      </Card>
    </section>
  );
}
