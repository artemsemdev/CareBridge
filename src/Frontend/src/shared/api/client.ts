import createClient from "openapi-fetch";
import type { Client, Middleware } from "openapi-fetch";
import { ApiError, NetworkError } from "@/shared/api/api-error";

/**
 * The anti-forgery header of ADR-018 §1: the BFF rejects every `/api/*` and `/bff/*` request without it (`401`).
 * A custom header forces a CORS preflight, which the BFF never allows, so a cross-site page cannot send it.
 */
export const csrfHeader = { name: "X-CSRF", value: "1" } as const;

/** Adds `X-CSRF: 1` to every request. */
export const csrfMiddleware: Middleware = {
  onRequest({ request }) {
    request.headers.set(csrfHeader.name, csrfHeader.value);
    return request;
  },
};

function isAbortError(error: unknown): boolean {
  return error instanceof Error && error.name === "AbortError";
}

/**
 * Turns every response outside 2xx into a thrown `ApiError` (problem details parsed; `UnauthorizedError` for a 401)
 * and a failed `fetch` into a `NetworkError`. A cancelled request (TanStack Query aborts the queries it no longer
 * needs) keeps its `AbortError`.
 */
export const errorMiddleware: Middleware = {
  async onResponse({ response }) {
    if (!response.ok) {
      throw await ApiError.fromResponse(response);
    }
    return undefined;
  },
  onError({ error }) {
    return isAbortError(error) ? undefined : new NetworkError(error);
  },
};

export interface ApiClientOptions {
  /** The BFF's origin. Default: the page's own origin, since the BFF serves the SPA (ADR-018). */
  origin?: string;
}

/**
 * Creates the typed client of one bounded context. It calls the BFF on the page's own origin under
 * `/api/<context>`, which YARP proxies to the context's service (ADR-018), with:
 *
 * - `credentials: "same-origin"`: the browser sends the BFF's session cookie, and nothing to another origin;
 * - `X-CSRF: 1` on every request (`csrfMiddleware`);
 * - typed errors (`errorMiddleware`): a call either returns the success body or throws `ApiError` / `NetworkError`.
 *
 * Features do not call this: `pnpm api:generate` creates one client per context in `@/shared/api/generated/<context>`.
 */
export function createApiClient<Paths extends object>(
  context: string,
  { origin = globalThis.location.origin }: ApiClientOptions = {},
): Client<Paths> {
  const client = createClient<Paths>({
    // Absolute, so the Request constructor never has to resolve a relative URL (Node's does not, in the tests).
    baseUrl: new URL(`/api/${context}`, origin).href,
    credentials: "same-origin",
    // Looked up on every call rather than captured once, so whatever wraps fetch later (MSW in the tests) applies.
    fetch: (request) => globalThis.fetch(request),
  });
  client.use(csrfMiddleware, errorMiddleware);
  return client;
}

interface FetchResult {
  data?: unknown;
  error?: unknown;
  response: Response;
}

/**
 * Awaits an openapi-fetch call and returns its success body, typed from the OpenAPI document:
 * `const item = await unwrap(sampleContextApi.GET("/v1/example-items/{id}", { params: { path: { id } } }))`.
 *
 * The client's `errorMiddleware` already throws for every failure, so the error branch only matters for a client
 * created without it; it throws the same `ApiError` there.
 */
export async function unwrap<Result extends FetchResult>(
  call: Promise<Result>,
): Promise<Exclude<Result["data"], undefined>> {
  const { data, error, response } = await call;
  if (error !== undefined || !response.ok) {
    throw ApiError.fromBody(response, error);
  }
  return data as Exclude<Result["data"], undefined>;
}

/** A success body with the version the API sent for it (`ETag`), to send back in `If-Match` when changing it. */
export interface Versioned<Data> {
  data: Data;
  /** The response's `ETag` header as sent (a quoted strong tag such as `"7"`), or `null` when it had none. */
  etag: string | null;
}

/**
 * `unwrap` for a resource under optimistic concurrency (docs/developer/api-conventions.md): returns the success body
 * and its `ETag`, which the client sends back unchanged in `If-Match` with its next change of the resource. The API
 * answers `428` without the header and `412` when the resource changed since that version.
 */
export async function unwrapVersioned<Result extends FetchResult>(
  call: Promise<Result>,
): Promise<Versioned<Exclude<Result["data"], undefined>>> {
  const result = await call;
  const data = await unwrap(Promise.resolve(result));
  return { data, etag: result.response.headers.get("ETag") };
}
