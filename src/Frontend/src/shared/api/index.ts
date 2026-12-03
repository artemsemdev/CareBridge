// The API layer's public surface (see README.md in this folder). The generated types and the per-context clients
// are imported from their own modules: `import { sampleContextApi } from "@/shared/api/generated/sample-context"`.
export {
  ApiError,
  NetworkError,
  UnauthorizedError,
  isApiError,
  isUnauthorizedError,
} from "@/shared/api/api-error";
export type { ApiErrorInit, FieldErrors } from "@/shared/api/api-error";
export {
  createApiClient,
  csrfHeader,
  csrfMiddleware,
  errorMiddleware,
  unwrap,
  unwrapVersioned,
} from "@/shared/api/client";
export type { ApiClientOptions, Versioned } from "@/shared/api/client";
export { toErrorNotice, toFormErrors } from "@/shared/api/error-mapping";
export type {
  ErrorNotice,
  FormErrors,
  ToFormErrorsOptions,
} from "@/shared/api/error-mapping";
export { parseProblemDetails } from "@/shared/api/problem-details";
export type { ProblemDetails } from "@/shared/api/problem-details";
export {
  createQueryClient,
  defaultStaleTime,
  maxRetries,
  shouldRetry,
} from "@/shared/api/query-client";
export type { QueryClientOptions } from "@/shared/api/query-client";
export { createQueryKeys } from "@/shared/api/query-keys";
export { SubmissionKey } from "@/shared/api/submission-key";
