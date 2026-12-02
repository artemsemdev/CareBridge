import { HttpResponse } from "msw";
import { csrfHeader } from "@/shared/api/client";
import type { ProblemDetails } from "@/shared/api/problem-details";

/**
 * What the BFF does with an `/api/*` request that lacks `X-CSRF: 1` (ADR-018 §1): a `401` problem. The generated
 * MSW handlers call it first, so every test that goes through them also checks that the client sent the header.
 * Returns `undefined` when the header is there.
 */
export function rejectWithoutCsrfHeader(
  request: Request,
): HttpResponse<ProblemDetails> | undefined {
  if (request.headers.get(csrfHeader.name) === csrfHeader.value) {
    return undefined;
  }
  return HttpResponse.json<ProblemDetails>(
    {
      type: "https://tools.ietf.org/html/rfc9110#section-15.5.2",
      title: "Unauthorized",
      status: 401,
      detail: `The ${csrfHeader.name} header is missing.`,
    },
    { status: 401, headers: { "Content-Type": "application/problem+json" } },
  );
}

/** A problem details response for `server.use(...)` overrides in tests: `problemResponse(404, { detail: "..." })`. */
export function problemResponse(
  status: number,
  problem: Omit<ProblemDetails, "status"> = {},
): HttpResponse<ProblemDetails> {
  return HttpResponse.json<ProblemDetails>(
    {
      title: "Error",
      traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
      ...problem,
      status,
    },
    { status, headers: { "Content-Type": "application/problem+json" } },
  );
}
