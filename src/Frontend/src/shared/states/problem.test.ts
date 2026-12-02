import { describe, expect, it, vi } from "vitest";
import { ApiError, NetworkError, UnauthorizedError } from "@/shared/api";
import { toProblemDetails, validationErrors } from "@/shared/states/problem";

const traceId = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";

describe("toProblemDetails", () => {
  it("shows a client error's own title and detail, with its status and trace ID", () => {
    const error = new ApiError({
      status: 404,
      title: "Case not found",
      detail: "No case with this ID exists.",
      traceId,
    });

    expect(toProblemDetails(error)).toEqual({
      title: "Case not found",
      detail: "No case with this ID exists.",
      status: 404,
      traceId,
    });
  });

  it("gives a server error a generic message but keeps the trace ID", () => {
    const error = new ApiError({
      status: 500,
      title: "Internal Server Error",
      detail: "NullReferenceException in CaseRepository",
      traceId,
    });

    expect(toProblemDetails(error)).toEqual({
      title: "Something went wrong",
      detail: "Try again in a moment.",
      status: 500,
      traceId,
    });
  });

  it("keeps the validation errors of a validation problem", () => {
    const error = new ApiError({
      status: 400,
      title: "One or more validation errors occurred.",
      errors: { dueDate: ["The due date must be in the future."] },
    });

    expect(toProblemDetails(error)).toEqual({
      title: "Check the highlighted fields",
      detail: "Some values are not valid.",
      status: 400,
      errors: { dueDate: ["The due date must be in the future."] },
    });
  });

  it("uses the notices of #53 for an expired session and a network failure", () => {
    expect(
      toProblemDetails(new UnauthorizedError({ status: 401, title: "x" })),
    ).toMatchObject({ title: "Your session has ended", status: 401 });
    expect(toProblemDetails(new NetworkError(new TypeError("x")))).toEqual({
      title: "Can't reach CareBridge",
      detail: "Check your connection and try again.",
    });
  });

  it("shows another error's message in development builds only", () => {
    const error = new Error("Cannot read properties of undefined");

    vi.stubEnv("DEV", true);
    expect(toProblemDetails(error)).toEqual({
      title: "Something went wrong",
      detail: "Cannot read properties of undefined",
    });

    vi.stubEnv("DEV", false);
    expect(toProblemDetails(error)).toEqual({
      title: "Something went wrong",
      detail: "Try again.",
    });
  });

  it("handles a thrown value that is not an error", () => {
    expect(toProblemDetails("boom")).toEqual({
      title: "Something went wrong",
      detail: "Try again.",
    });
  });
});

describe("validationErrors", () => {
  it("lists the fields with messages", () => {
    expect(
      validationErrors({
        errors: { title: ["Required.", "Too short."], notes: [] },
      }),
    ).toEqual([{ field: "title", messages: ["Required.", "Too short."] }]);
    expect(validationErrors({ title: "Conflict" })).toEqual([]);
  });
});
