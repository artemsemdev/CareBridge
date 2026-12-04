import { mutationOptions, queryOptions } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import {
  createQueryKeys,
  isApiError,
  unwrap,
  unwrapVersioned,
} from "@/shared/api";
import { coordinationApi } from "@/shared/api/generated/coordination";
import type { CreateAppointmentRequest } from "@/shared/api/generated/coordination";

/**
 * The query keys of the appointments: `["coordination", "appointments", ...]`. A case's appointments are
 * `forCase(caseId)`; every change invalidates `all`.
 */
export const appointmentKeys = {
  ...createQueryKeys("coordination", "appointments"),
  forCase: (caseId: string) =>
    ["coordination", "appointments", "case", caseId] as const,
};

/** The most appointments a case's tab shows: the first page of 100, in start order. */
export const caseAppointmentsLimit = 100;

/** The appointments of one case, in start order (`GET /v1/appointments?caseId=`), every status. */
export function caseAppointmentsQueryOptions(caseId: string) {
  return queryOptions({
    queryKey: appointmentKeys.forCase(caseId),
    queryFn: ({ signal }) =>
      unwrap(
        coordinationApi.GET("/v1/appointments", {
          params: { query: { caseId, pageSize: caseAppointmentsLimit } },
          signal,
        }),
      ),
  });
}

/** The lifecycle actions of an appointment (`coordination.write`). */
export type AppointmentAction = "book" | "complete" | "cancel" | "markNoShow";

export interface AppointmentTransitionVariables {
  id: string;
  /** The appointment's version as the user saw it (the list item's `etag`). */
  etag: string;
  action: AppointmentAction;
}

/** `true` for the API's `412`: the appointment changed since it was read. */
export function isStaleAppointmentError(error: unknown): boolean {
  return isApiError(error) && error.status === 412;
}

function transition({ id, etag, action }: AppointmentTransitionVariables) {
  const params = { path: { id }, header: { "If-Match": etag } };
  switch (action) {
    case "book":
      return coordinationApi.POST("/v1/appointments/{id}:book", { params });
    case "complete":
      return coordinationApi.POST("/v1/appointments/{id}:complete", {
        params,
      });
    case "cancel":
      return coordinationApi.POST("/v1/appointments/{id}:cancel", { params });
    case "markNoShow":
      return coordinationApi.POST("/v1/appointments/{id}:markNoShow", {
        params,
      });
  }
}

/** What an appointment change does: whatever happened, the appointments are read again before it settles. */
function refreshAppointments(queryClient: QueryClient) {
  return {
    onSettled: () =>
      queryClient.invalidateQueries({ queryKey: appointmentKeys.all }),
  };
}

/** Books, completes, cancels or marks a no-show (`POST /v1/appointments/{id}:<action>`, `If-Match`). */
export function appointmentTransitionMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...appointmentKeys.all, "transition"],
    mutationFn: (variables: AppointmentTransitionVariables) =>
      unwrapVersioned(transition(variables)),
    ...refreshAppointments(queryClient),
  });
}

export interface CreateAppointmentVariables {
  request: CreateAppointmentRequest;
  idempotencyKey: string;
}

/** Proposes an appointment for a case (`POST /v1/appointments`, `coordination.write`, `Idempotency-Key`). */
export function createAppointmentMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...appointmentKeys.all, "create"],
    mutationFn: ({ request, idempotencyKey }: CreateAppointmentVariables) =>
      unwrapVersioned(
        coordinationApi.POST("/v1/appointments", {
          params: { header: { "Idempotency-Key": idempotencyKey } },
          body: request,
        }),
      ),
    ...refreshAppointments(queryClient),
  });
}
