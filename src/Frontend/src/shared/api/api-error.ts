import { parseProblemDetails } from "@/shared/api/problem-details";
import type { ProblemDetails } from "@/shared/api/problem-details";

/** Validation messages per field, keyed by JSON property name as the API sends them. */
export type FieldErrors = Readonly<Record<string, readonly string[]>>;

/** What a constructor needs; `fromResponse` and `fromBody` fill it from a response. */
export interface ApiErrorInit {
  status: number;
  title: string;
  detail?: string | undefined;
  type?: string | undefined;
  instance?: string | undefined;
  traceId?: string | undefined;
  errors?: FieldErrors | undefined;
  problem?: ProblemDetails | undefined;
}

/** The parts of a `Response` the mapping reads, so a test can pass a plain object. */
type ResponseHead = Pick<Response, "status" | "statusText" | "headers">;

const reasonPhrases: Readonly<Record<number, string>> = {
  400: "Bad Request",
  401: "Unauthorized",
  403: "Forbidden",
  404: "Not Found",
  408: "Request Timeout",
  409: "Conflict",
  412: "Precondition Failed",
  413: "Content Too Large",
  415: "Unsupported Media Type",
  422: "Unprocessable Content",
  429: "Too Many Requests",
  500: "Internal Server Error",
  502: "Bad Gateway",
  503: "Service Unavailable",
  504: "Gateway Timeout",
};

/** Plain-text bodies longer than this are cut: a proxy error page is not a message for the UI. */
const maxTextDetailLength = 500;

function isJson(contentType: string | null): boolean {
  return contentType !== null && /[/+]json\b/i.test(contentType);
}

function isPlainText(contentType: string | null): boolean {
  return contentType !== null && /^text\/plain\b/i.test(contentType);
}

/**
 * A failed API call: a response outside 2xx. Every CareBridge API answers errors with RFC 9457 problem details, which
 * this class exposes as typed fields; other bodies (a proxy's plain-text error, an empty body) still give the status
 * and a title.
 *
 * - `errors` is the validation map of a `400` (or `422`) problem, JSON property name → messages; empty otherwise.
 *   `toFormErrors` turns it into field errors for a form.
 * - `traceId` identifies the request in the Aspire dashboard and Azure Monitor: show it with unexpected errors.
 * - A `401` is an `UnauthorizedError`, a subclass, so the router (#54) can tell "sign in again" from other errors.
 */
export class ApiError extends Error {
  override readonly name: string = "ApiError";
  readonly status: number;
  readonly title: string;
  readonly detail: string | undefined;
  readonly type: string | undefined;
  readonly instance: string | undefined;
  readonly traceId: string | undefined;
  readonly errors: FieldErrors;
  /** The problem details as received, extension members included; `undefined` when the body was not a problem. */
  readonly problem: ProblemDetails | undefined;

  constructor(init: ApiErrorInit) {
    super(
      init.detail === undefined ? init.title : `${init.title}: ${init.detail}`,
    );
    this.status = init.status;
    this.title = init.title;
    this.detail = init.detail;
    this.type = init.type;
    this.instance = init.instance;
    this.traceId = init.traceId;
    this.errors = init.errors ?? {};
    this.problem = init.problem;
  }

  /** `true` when the API rejected the input field by field (a validation problem with an `errors` map). */
  get isValidation(): boolean {
    return Object.keys(this.errors).length > 0;
  }

  /** Reads the body of a failed response and maps it. The body is consumed. */
  static async fromResponse(response: Response): Promise<ApiError> {
    let text = "";
    try {
      text = await response.text();
    } catch {
      // An unreadable body leaves the status and the reason phrase, which is still a useful error.
    }
    let body: unknown = text;
    if (isJson(response.headers.get("content-type")) && text !== "") {
      try {
        body = JSON.parse(text);
      } catch {
        body = undefined;
      }
    }
    return ApiError.fromBody(response, body);
  }

  /**
   * Maps a failed response whose body is already read: a parsed JSON value, the raw text, or `undefined`. openapi-fetch
   * returns the body in this form as `error`.
   */
  static fromBody(response: ResponseHead, body: unknown): ApiError {
    const problem = parseProblemDetails(body);
    const contentType = response.headers.get("content-type");
    const text =
      problem === undefined &&
      typeof body === "string" &&
      body.trim() !== "" &&
      isPlainText(contentType)
        ? body.trim().slice(0, maxTextDetailLength)
        : undefined;
    const status = response.status;
    const init: ApiErrorInit = {
      status,
      // HTTP/2 has no reason phrase, so statusText is often empty.
      title:
        problem?.title ??
        (response.statusText || undefined) ??
        reasonPhrases[status] ??
        `Request failed with status ${String(status)}`,
      detail: problem?.detail ?? text,
      type: problem?.type,
      instance: problem?.instance,
      traceId: problem?.traceId,
      errors: problem?.errors,
      problem,
    };
    return status === 401 ? new UnauthorizedError(init) : new ApiError(init);
  }
}

/**
 * A `401`: the BFF session is missing or has expired (or the `X-CSRF` header was missing, ADR-018). The router (#54)
 * turns it into a login redirect; `createQueryClient({ onUnauthorized })` is the hook for that.
 */
export class UnauthorizedError extends ApiError {
  override readonly name: string = "UnauthorizedError";
}

/**
 * The request never got a response: the network is down, DNS failed, or the BFF is unreachable. It is retried
 * (`shouldRetry`); the original error is the `cause`.
 */
export class NetworkError extends Error {
  override readonly name: string = "NetworkError";

  constructor(cause: unknown) {
    super("The request did not reach the server.", { cause });
  }
}

export function isApiError(error: unknown): error is ApiError {
  return error instanceof ApiError;
}

export function isUnauthorizedError(
  error: unknown,
): error is UnauthorizedError {
  return error instanceof UnauthorizedError;
}
