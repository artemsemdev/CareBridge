import { describe, expect, it } from "vitest";
import { parseProblemDetails } from "@/shared/api/problem-details";

describe("parseProblemDetails", () => {
  it("reads the RFC 9457 members, the traceId and the extension members", () => {
    const problem = parseProblemDetails({
      type: "https://tools.ietf.org/html/rfc9110#section-15.5.10",
      title: "Conflict",
      status: 409,
      detail: "The case is already closed.",
      instance: "/api/v1/cases/42/close",
      traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
      caseStatus: "Closed",
    });

    expect(problem).toEqual({
      type: "https://tools.ietf.org/html/rfc9110#section-15.5.10",
      title: "Conflict",
      status: 409,
      detail: "The case is already closed.",
      instance: "/api/v1/cases/42/close",
      traceId: "4bf92f3577b34da6a3ce929d0e0e4736",
      caseStatus: "Closed",
    });
  });

  it("reads the errors of a validation problem, keeping only string messages", () => {
    const problem = parseProblemDetails({
      title: "One or more validation errors occurred.",
      status: 400,
      errors: {
        title: ["Required."],
        "items[0].name": "Too long.",
        count: [1],
      },
    });

    expect(problem?.errors).toEqual({
      title: ["Required."],
      "items[0].name": ["Too long."],
    });
  });

  it("accepts a numeric string status, as the .NET OpenAPI schema allows", () => {
    expect(parseProblemDetails({ status: "404" })?.status).toBe(404);
  });

  it("drops members of the wrong type", () => {
    expect(
      parseProblemDetails({ title: 42, status: "x", detail: "Kept." }),
    ).toEqual({ detail: "Kept." });
  });

  it.each([
    ["a string", "Bad Gateway"],
    ["null", null],
    ["an array", [{ title: "x" }]],
    ["an object with no problem member", { id: "42" }],
  ])("returns undefined for %s", (_, body) => {
    expect(parseProblemDetails(body)).toBeUndefined();
  });
});
