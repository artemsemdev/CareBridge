import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { toast } from "sonner";
import {
  appointmentTransitionMutationOptions,
  isStaleAppointmentError,
} from "@/features/coordination/api/appointments";
import type { AppointmentAction } from "@/features/coordination/api/appointments";
import {
  appointmentActionDone,
  appointmentName,
} from "@/features/coordination/appointments/appointment-rules";
import { isApiError } from "@/shared/api";
import type { ProblemDetails } from "@/shared/api";
import type { AppointmentResponse } from "@/shared/api/generated/coordination";
import { toProblemDetails } from "@/shared/states/problem";

/**
 * What the last failed change leaves on screen, after the appointments have been read again: `stale` when the
 * appointment changed since it was read (`412`), `refused` when its status or its start no longer allows the change
 * (`409`), or the API's problem.
 */
export type AppointmentNotice =
  | { kind: "stale"; action: AppointmentAction; name: string }
  | {
      kind: "refused";
      action: AppointmentAction;
      name: string;
      detail: string;
    }
  | { kind: "problem"; problem: ProblemDetails };

/**
 * The lifecycle changes of a case's appointments (`coordination.write`), each over the version the user saw (the
 * list item's `etag`, in `If-Match`). Success is a toast; whatever happens the appointments are read again. A failure
 * becomes a notice, so the list stays usable. `pending` holds the appointments with a change running.
 */
export function useAppointmentActions() {
  const queryClient = useQueryClient();
  const transition = useMutation(
    appointmentTransitionMutationOptions(queryClient),
  );
  const [notice, setNotice] = useState<AppointmentNotice>();
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());

  function track(id: string, running: boolean) {
    setPending((previous) => {
      const next = new Set(previous);
      if (running) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }

  async function act(
    appointment: AppointmentResponse,
    action: AppointmentAction,
  ): Promise<boolean> {
    setNotice(undefined);
    track(appointment.id, true);
    const name = appointmentName(appointment);
    try {
      await transition.mutateAsync({
        id: appointment.id,
        etag: appointment.etag,
        action,
      });
      toast.success(appointmentActionDone[action], { description: name });
      return true;
    } catch (error) {
      if (isStaleAppointmentError(error)) {
        setNotice({ kind: "stale", action, name });
      } else if (isApiError(error) && error.status === 409) {
        setNotice({
          kind: "refused",
          action,
          name,
          detail: error.detail ?? error.title,
        });
      } else {
        setNotice({ kind: "problem", problem: toProblemDetails(error) });
      }
      return false;
    } finally {
      track(appointment.id, false);
    }
  }

  return {
    notice,
    pending,
    act,
    dismissNotice: () => {
      setNotice(undefined);
    },
  };
}
