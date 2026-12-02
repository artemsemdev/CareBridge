import { describe, expect, it } from "vitest";
import {
  ApiError,
  NetworkError,
  UnauthorizedError,
} from "@/shared/api/api-error";
import type { ApiErrorInit } from "@/shared/api/api-error";
import { toErrorNotice, toFormErrors } from "@/shared/api/error-mapping";

const traceId = "4bf92f3577b34da6a3ce929d0e0e4736";

function apiError(init: Partial<ApiErrorInit> & { status: number }): ApiError {
  return new ApiError({ title: "Error", ...init });
}

const validationError = apiError({
  status: 400,
  title: "One or more validation errors occurred.",
  errors: {
    title: [
      "The Title field is required.",
      "The title must be at most 200 characters.",
    ],
    dueDate: ["The due date must be in the future."],
    "": ["The request is not valid."],
  },
  traceId,
});

describe("toFormErrors", () => {
  it("turns validation errors into one message per field", () => {
    expect(toFormErrors(validationError)).toEqual({
      fieldErrors: {
        title:
          "The Title field is required. The title must be at most 200 characters.",
        dueDate: "The due date must be in the future.",
      },
      formErrors: ["The request is not valid."],
    });
  });

  it("moves errors of fields the form does not show to the form-level messages", () => {
    expect(toFormErrors(validationError, { fields: ["title"] })).toEqual({
      fieldErrors: {
        title:
          "The Title field is required. The title must be at most 200 characters.",
      },
      formErrors: [
        "The due date must be in the future.",
        "The request is not valid.",
      ],
    });
  });

  it("turns any other error into a single form-level message", () => {
    expect(
      toFormErrors(
        apiError({ status: 409, title: "Conflict", detail: "Already closed." }),
      ),
    ).toEqual({ fieldErrors: {}, formErrors: ["Already closed."] });
    expect(toFormErrors(new NetworkError(new TypeError("offline")))).toEqual({
      fieldErrors: {},
      formErrors: ["Check your connection and try again."],
    });
  });
});

describe("toErrorNotice", () => {
  it("explains a network error", () => {
    expect(toErrorNotice(new NetworkError(new TypeError("offline")))).toEqual({
      title: "Can't reach CareBridge",
      description: "Check your connection and try again.",
    });
  });

  it("asks to sign in again after a 401", () => {
    expect(
      toErrorNotice(
        new UnauthorizedError({ status: 401, title: "Unauthorized" }),
      ),
    ).toEqual({
      title: "Your session has ended",
      description: "Sign in again to continue.",
    });
  });

  it("explains a 403, with the API's detail when there is one", () => {
    expect(toErrorNotice(apiError({ status: 403 }))).toEqual({
      title: "You don't have access",
      description: "Your role doesn't allow this action.",
    });
    expect(
      toErrorNotice(
        apiError({ status: 403, detail: "Only the assignee can do this." }),
      ),
    ).toEqual({
      title: "You don't have access",
      description: "Only the assignee can do this.",
    });
  });

  it("points to the fields for a validation problem", () => {
    expect(toErrorNotice(validationError)).toEqual({
      title: "Check the highlighted fields",
      description: "Some values are not valid.",
    });
  });

  it("uses the problem's title and detail for other 4xx errors", () => {
    expect(
      toErrorNotice(
        apiError({
          status: 409,
          title: "Conflict",
          detail: "Already closed.",
          traceId,
        }),
      ),
    ).toEqual({ title: "Conflict", description: "Already closed.", traceId });
    expect(
      toErrorNotice(apiError({ status: 404, title: "Not Found" })),
    ).toEqual({
      title: "Not Found",
    });
  });

  it("hides the server's text for a 5xx and shows the trace id", () => {
    expect(
      toErrorNotice(
        apiError({
          status: 500,
          title: "Internal",
          detail: "NullReferenceException",
          traceId,
        }),
      ),
    ).toEqual({
      title: "Something went wrong",
      description: "Try again in a moment.",
      traceId,
    });
  });

  it("has a generic message for anything else", () => {
    expect(toErrorNotice(new Error("bug"))).toEqual({
      title: "Something went wrong",
      description: "Try again.",
    });
  });
});
