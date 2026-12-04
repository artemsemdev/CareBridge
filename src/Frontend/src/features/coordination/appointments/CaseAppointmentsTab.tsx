import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CalendarPlusIcon } from "lucide-react";
import { useId, useRef, useState } from "react";
import { toast } from "sonner";
import {
  caseAppointmentsQueryOptions,
  createAppointmentMutationOptions,
} from "@/features/coordination/api/appointments";
import { appointmentName } from "@/features/coordination/appointments/appointment-rules";
import { AppointmentList } from "@/features/coordination/appointments/AppointmentList";
import { AppointmentNoticeAlert } from "@/features/coordination/appointments/AppointmentNoticeAlert";
import type { ProposeAppointmentFormOutput } from "@/features/coordination/appointments/propose-appointment-schema";
import { ProposeAppointmentForm } from "@/features/coordination/appointments/ProposeAppointmentForm";
import type { MilestoneOption } from "@/features/coordination/appointments/ProposeAppointmentForm";
import { useAppointmentActions } from "@/features/coordination/appointments/use-appointment-actions";
import { SubmissionKey } from "@/shared/api";
import { useMinuteClock } from "@/shared/hooks/use-minute-clock";
import { LoadingSkeleton } from "@/shared/states/LoadingSkeleton";
import { toProblemDetails } from "@/shared/states/problem";
import { ProblemDetailsAlert } from "@/shared/states/ProblemDetailsAlert";
import { Button } from "@/shared/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/ui/card";

/** A milestone of the case's care plan, as the case carries it (`CaseResponse.carePlan.milestones`). */
export interface CaseMilestone extends MilestoneOption {
  status: string;
}

export interface CaseAppointmentsTabProps {
  caseId: string;
  /** The milestones of the case's care plan: the open ones can be fulfilled, every one is named in the list. */
  milestones: readonly CaseMilestone[];
  /** `coordination.write`: propose, book, complete, cancel and mark a no-show. */
  canWrite: boolean;
  /** The time the form checks against (stories and tests). Default: now. */
  now?: Date;
}

/**
 * The Appointments tab of a case (#82), for `coordination.read`: the case's appointments in start order
 * (`GET /v1/appointments?caseId=`), the missed and overdue ones marked, and with `coordination.write` (Cora) the form
 * that proposes one (with an `Idempotency-Key`) and the lifecycle actions (with the appointment's ETag in `If-Match`;
 * a `412` or `409` reads the list again and says so). Dr. Lee and Omar see the same list without them.
 */
export function CaseAppointmentsTab({
  caseId,
  milestones,
  canWrite,
  now,
}: CaseAppointmentsTabProps) {
  const headingId = useId();
  const clock = useMinuteClock();
  const queryClient = useQueryClient();
  const query = useQuery(caseAppointmentsQueryOptions(caseId));
  const create = useMutation(createAppointmentMutationOptions(queryClient));
  const actions = useAppointmentActions();
  const submissionKey = useRef<SubmissionKey | null>(null);
  const [proposing, setProposing] = useState(false);
  const openMilestones = milestones.filter(
    (milestone) => milestone.status === "pending" || milestone.status === "due",
  );
  const milestoneTitles = new Map(
    milestones.map((milestone) => [milestone.id, milestone.title]),
  );

  async function propose(appointment: ProposeAppointmentFormOutput) {
    const request = { caseId, ...appointment };
    submissionKey.current ??= new SubmissionKey();
    const { data } = await create.mutateAsync({
      request,
      idempotencyKey: submissionKey.current.for(request),
    });
    submissionKey.current.reset();
    setProposing(false);
    toast.success("Appointment proposed", {
      description: `${appointmentName(data)}. Book it once the time is confirmed.`,
    });
  }

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id={headingId} className="text-lg font-semibold">
          Appointments
        </h2>
        {canWrite && !proposing && (
          <Button
            onClick={() => {
              setProposing(true);
            }}
          >
            <CalendarPlusIcon aria-hidden="true" />
            Propose appointment
          </Button>
        )}
      </div>
      {proposing && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h3>Propose an appointment</h3>
            </CardTitle>
          </CardHeader>
          <CardContent>
            <ProposeAppointmentForm
              milestones={openMilestones}
              onSubmit={propose}
              onCancel={() => {
                setProposing(false);
              }}
              now={now}
            />
          </CardContent>
        </Card>
      )}
      {actions.notice !== undefined && (
        <AppointmentNoticeAlert
          notice={actions.notice}
          onDismiss={actions.dismissNotice}
        />
      )}
      {query.isPending ? (
        <LoadingSkeleton variant="list" label="Loading the appointments…" />
      ) : query.isError ? (
        <ProblemDetailsAlert
          problem={toProblemDetails(query.error)}
          action={
            <Button
              variant="outline"
              size="sm"
              onClick={() => {
                void query.refetch();
              }}
            >
              Try again
            </Button>
          }
        />
      ) : (
        <AppointmentList
          appointments={query.data.items}
          now={now?.getTime() ?? clock}
          milestoneTitles={milestoneTitles}
          canWrite={canWrite}
          pending={actions.pending}
          onAction={(appointment, action) => {
            void actions.act(appointment, action);
          }}
        />
      )}
    </section>
  );
}
