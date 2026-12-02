import {
  ApiError,
  NetworkError,
  UnauthorizedError,
} from "@/shared/api/api-error";

/**
 * A failed submit, split for a form: messages per field, and the messages that belong to no field. Framework-free:
 * a form library (React Hook Form arrives with the first form) maps it with `setError(field, { message })`.
 */
export interface FormErrors {
  /** One message per field, keyed by the API's JSON property name (`title`, `items[0].name`). */
  fieldErrors: Record<string, string>;
  /** Messages for the form as a whole: the request-level errors, unknown fields, or the error itself. */
  formErrors: string[];
}

export interface ToFormErrorsOptions {
  /**
   * The fields the form shows. Errors for any other key go to `formErrors`, so no message is lost. Default: every
   * key is a field.
   */
  fields?: readonly string[];
}

/** A message for a toast or an inline alert. */
export interface ErrorNotice {
  title: string;
  description?: string;
  /** For unexpected errors: the id that support searches the traces by. */
  traceId?: string;
}

/**
 * Maps a failed mutation to form errors. A validation problem (`ApiError.errors`) becomes field errors, keyed as
 * the API sends them; any other error becomes a single form-level message (`toErrorNotice`).
 */
export function toFormErrors(
  error: unknown,
  { fields }: ToFormErrorsOptions = {},
): FormErrors {
  if (!(error instanceof ApiError) || !error.isValidation) {
    const notice = toErrorNotice(error);
    return {
      fieldErrors: {},
      formErrors: [notice.description ?? notice.title],
    };
  }
  const fieldErrors: Record<string, string> = {};
  const formErrors: string[] = [];
  for (const [key, messages] of Object.entries(error.errors)) {
    const isField =
      key !== "" && (fields === undefined || fields.includes(key));
    if (isField) {
      fieldErrors[key] = messages.join(" ");
    } else {
      formErrors.push(...messages);
    }
  }
  return { fieldErrors, formErrors };
}

/**
 * Maps any error to a short message for a toast or an alert. Server-provided text is used when the API wrote it for
 * people (problem `detail` of a 4xx); unexpected failures get a generic message and the `traceId`.
 */
export function toErrorNotice(error: unknown): ErrorNotice {
  if (error instanceof NetworkError) {
    return {
      title: "Can't reach CareBridge",
      description: "Check your connection and try again.",
    };
  }
  if (error instanceof UnauthorizedError) {
    return {
      title: "Your session has ended",
      description: "Sign in again to continue.",
    };
  }
  if (!(error instanceof ApiError)) {
    return { title: "Something went wrong", description: "Try again." };
  }
  if (error.status === 403) {
    return {
      title: "You don't have access",
      description: error.detail ?? "Your role doesn't allow this action.",
    };
  }
  if (error.isValidation) {
    return {
      title: "Check the highlighted fields",
      description: error.detail ?? "Some values are not valid.",
    };
  }
  const notice: ErrorNotice =
    error.status < 500
      ? { title: error.title }
      : {
          title: "Something went wrong",
          description: "Try again in a moment.",
        };
  if (error.status < 500 && error.detail !== undefined) {
    notice.description = error.detail;
  }
  if (error.traceId !== undefined) {
    notice.traceId = error.traceId;
  }
  return notice;
}
