import { describe, expect, it, vi } from "vitest";
import {
  ApiError,
  NetworkError,
  UnauthorizedError,
} from "@/shared/api/api-error";
import {
  createQueryClient,
  defaultStaleTime,
  maxRetries,
  shouldRetry,
} from "@/shared/api/query-client";

function apiError(status: number): ApiError {
  return ApiError.fromBody(new Response(null, { status }), undefined);
}

describe("shouldRetry", () => {
  it("retries a network error", () => {
    expect(
      shouldRetry(0, new NetworkError(new TypeError("Failed to fetch"))),
    ).toBe(true);
  });

  it.each([408, 429, 502, 503, 504])("retries a %i", (status) => {
    expect(shouldRetry(0, apiError(status))).toBe(true);
  });

  it.each([400, 401, 403, 404, 409, 422])("never retries a %i", (status) => {
    expect(shouldRetry(0, apiError(status))).toBe(false);
  });

  it("does not retry a 500: an unhandled exception usually repeats", () => {
    expect(shouldRetry(0, apiError(500))).toBe(false);
  });

  it("does not retry a bug in a query function", () => {
    expect(shouldRetry(0, new TypeError("x is undefined"))).toBe(false);
  });

  it(`stops after ${String(maxRetries)} retries`, () => {
    const error = apiError(503);

    expect(shouldRetry(maxRetries - 1, error)).toBe(true);
    expect(shouldRetry(maxRetries, error)).toBe(false);
  });
});

describe("createQueryClient", () => {
  it("sets the CareBridge defaults", () => {
    const { queries, mutations } = createQueryClient().getDefaultOptions();

    expect(queries?.staleTime).toBe(defaultStaleTime);
    expect(queries?.retry).toBe(shouldRetry);
    expect(mutations?.retry).toBe(false);
  });

  it("calls onUnauthorized for a 401 from a query", async () => {
    const onUnauthorized = vi.fn();
    const queryClient = createQueryClient({ onUnauthorized });
    const unauthorized = apiError(401);

    await expect(
      queryClient.query({
        queryKey: ["test"],
        queryFn: () => Promise.reject(unauthorized),
      }),
    ).rejects.toBe(unauthorized);

    expect(unauthorized).toBeInstanceOf(UnauthorizedError);
    expect(onUnauthorized).toHaveBeenCalledExactlyOnceWith(unauthorized);
  });

  it("calls onUnauthorized for a 401 from a mutation, and not for other errors", async () => {
    const onUnauthorized = vi.fn();
    const queryClient = createQueryClient({ onUnauthorized });
    const mutate = (error: Error) =>
      queryClient
        .getMutationCache()
        .build(queryClient, { mutationFn: () => Promise.reject(error) })
        .execute(undefined)
        .catch(() => undefined);

    await mutate(apiError(403));
    await mutate(apiError(401));

    expect(onUnauthorized).toHaveBeenCalledOnce();
  });

  it("works without an onUnauthorized hook", async () => {
    const queryClient = createQueryClient();

    await expect(
      queryClient.query({
        queryKey: ["test"],
        queryFn: () => Promise.reject(apiError(401)),
      }),
    ).rejects.toBeInstanceOf(UnauthorizedError);
  });
});
