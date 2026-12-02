import { describe, expect, it } from "vitest";
import {
  ApiError,
  NetworkError,
  UnauthorizedError,
  isApiError,
  isUnauthorizedError,
} from "@/shared/api/api-error";

const traceId = "4bf92f3577b34da6a3ce929d0e0e4736";

function problemResponse(status: number, body: object): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });
}

describe("ApiError.fromResponse", () => {
  it("maps application/problem+json to typed fields", async () => {
    const error = await ApiError.fromResponse(
      problemResponse(404, {
        type: "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        title: "Not Found",
        status: 404,
        detail: "Example item 42 does not exist.",
        instance: "/api/v1/example-items/42",
        traceId,
      }),
    );

    expect(error).toBeInstanceOf(ApiError);
    expect(error).not.toBeInstanceOf(UnauthorizedError);
    expect(error).toMatchObject({
      name: "ApiError",
      status: 404,
      title: "Not Found",
      detail: "Example item 42 does not exist.",
      type: "https://tools.ietf.org/html/rfc9110#section-15.5.5",
      instance: "/api/v1/example-items/42",
      traceId,
      errors: {},
      message: "Not Found: Example item 42 does not exist.",
    });
    expect(error.isValidation).toBe(false);
    expect(error.problem?.traceId).toBe(traceId);
  });

  it.each([400, 422])(
    "maps the errors of a %i validation problem to a field map",
    async (status) => {
      const error = await ApiError.fromResponse(
        problemResponse(status, {
          title: "One or more validation errors occurred.",
          status,
          errors: {
            title: ["The Title field is required."],
            "items[0].name": ["The name must be at most 200 characters."],
          },
          traceId,
        }),
      );

      expect(error.status).toBe(status);
      expect(error.isValidation).toBe(true);
      expect(error.errors).toEqual({
        title: ["The Title field is required."],
        "items[0].name": ["The name must be at most 200 characters."],
      });
    },
  );

  it("maps a 401 to an UnauthorizedError, for the router's login redirect", async () => {
    const error = await ApiError.fromResponse(
      problemResponse(401, { title: "Unauthorized", status: 401 }),
    );

    expect(error).toBeInstanceOf(UnauthorizedError);
    expect(error).toBeInstanceOf(ApiError);
    expect(error.name).toBe("UnauthorizedError");
    expect(isUnauthorizedError(error)).toBe(true);
  });

  it("maps a 401 without a body (the BFF's missing session) as well", async () => {
    const error = await ApiError.fromResponse(
      new Response(null, { status: 401 }),
    );

    expect(error).toBeInstanceOf(UnauthorizedError);
    expect(error.title).toBe("Unauthorized");
  });

  it("keeps a plain-text error body as the detail", async () => {
    const error = await ApiError.fromResponse(
      new Response("  Upstream request timeout  ", {
        status: 504,
        statusText: "Gateway Timeout",
        headers: { "Content-Type": "text/plain; charset=utf-8" },
      }),
    );

    expect(error).toMatchObject({
      status: 504,
      title: "Gateway Timeout",
      detail: "Upstream request timeout",
      errors: {},
      problem: undefined,
    });
  });

  it("cuts a long plain-text body", async () => {
    const error = await ApiError.fromResponse(
      new Response("x".repeat(2000), {
        status: 502,
        headers: { "Content-Type": "text/plain" },
      }),
    );

    expect(error.detail).toHaveLength(500);
  });

  it("ignores an HTML error page, which is not a message for the UI", async () => {
    const error = await ApiError.fromResponse(
      new Response("<html><body>502 Bad Gateway</body></html>", {
        status: 502,
        headers: { "Content-Type": "text/html" },
      }),
    );

    expect(error).toMatchObject({ status: 502, title: "Bad Gateway" });
    expect(error.detail).toBeUndefined();
  });

  it("survives a JSON content type with a body that is not JSON", async () => {
    const error = await ApiError.fromResponse(
      new Response("{not json", {
        status: 500,
        headers: { "Content-Type": "application/problem+json" },
      }),
    );

    expect(error).toMatchObject({
      status: 500,
      title: "Internal Server Error",
      problem: undefined,
    });
  });

  it("survives a body that cannot be read", async () => {
    const response = new Response("already read", { status: 503 });
    await response.text();

    const error = await ApiError.fromResponse(response);

    expect(error).toMatchObject({ status: 503, title: "Service Unavailable" });
  });

  it("falls back to a generic title for a status without a known phrase", async () => {
    const error = await ApiError.fromResponse(
      new Response(null, { status: 418 }),
    );

    expect(error.title).toBe("Request failed with status 418");
    expect(error.message).toBe("Request failed with status 418");
  });
});

describe("ApiError.fromBody", () => {
  it("maps a body that openapi-fetch has already parsed", () => {
    const error = ApiError.fromBody(
      new Response(null, {
        status: 409,
        headers: { "Content-Type": "application/problem+json" },
      }),
      { title: "Conflict", status: "409", detail: "Already closed." },
    );

    expect(error).toMatchObject({
      status: 409,
      title: "Conflict",
      detail: "Already closed.",
    });
  });
});

describe("NetworkError", () => {
  it("keeps the failure as its cause", () => {
    const cause = new TypeError("Failed to fetch");
    const error = new NetworkError(cause);

    expect(error.name).toBe("NetworkError");
    expect(error.cause).toBe(cause);
    expect(isApiError(error)).toBe(false);
  });
});
