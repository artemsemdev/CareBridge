import { ApiError, NetworkError, toErrorNotice } from "@/shared/api";
import type { ProblemDetails } from "@/shared/api";

/**
 * The problem details to show for anything thrown during rendering. The wording comes from `toErrorNotice` (#53), so
 * a failed query reads the same in the error boundary as in a toast: an `ApiError` keeps its status, trace ID and
 * validation errors, a `4xx` its own title and detail, and a `5xx` gets a generic message. Any other error gets a
 * generic message too; its own message, which may describe internals, is shown only in development builds.
 */
export function toProblemDetails(error: unknown): ProblemDetails {
  const notice = toErrorNotice(error);
  if (error instanceof ApiError) {
    const problem: ProblemDetails = {
      title: notice.title,
      status: error.status,
    };
    if (notice.description !== undefined) {
      problem.detail = notice.description;
    }
    if (error.traceId !== undefined) {
      problem.traceId = error.traceId;
    }
    if (error.isValidation) {
      problem.errors = Object.fromEntries(
        Object.entries(error.errors).map(([field, messages]) => [
          field,
          [...messages],
        ]),
      );
    }
    return problem;
  }
  const showMessage =
    import.meta.env.DEV &&
    error instanceof Error &&
    !(error instanceof NetworkError);
  return {
    title: notice.title,
    detail: showMessage ? error.message : notice.description,
  };
}

/** The validation messages of a problem (`errors`), as field and messages, with empty entries left out. */
export function validationErrors(
  problem: ProblemDetails,
): { field: string; messages: string[] }[] {
  return Object.entries(problem.errors ?? {})
    .filter(([, messages]) => messages.length > 0)
    .map(([field, messages]) => ({ field, messages }));
}
