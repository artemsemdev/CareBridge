// @vitest-environment node
import { describe, expect, it } from "vitest";
import {
  exampleFromMediaType,
  exampleFromSchema,
  renderMswHandlers,
  toIdentifier,
} from "./msw-handlers.ts";
import type { JsonObject } from "./openapi-document.ts";

const document: JsonObject = {
  openapi: "3.1.1",
  paths: {
    "/v1/cases/{caseId}": {
      get: {
        operationId: "GetCase",
        responses: {
          "200": {
            description: "OK",
            content: {
              "application/json": {
                schema: { $ref: "#/components/schemas/Case" },
              },
            },
          },
          "404": { description: "Not Found" },
        },
      },
      delete: {
        operationId: "DeleteCase",
        responses: { "204": { description: "No Content" } },
      },
    },
    "/v1/cases/search": {
      get: {
        responses: {
          "200": {
            description: "OK",
            content: {
              "application/json": {
                schema: {
                  type: "array",
                  items: { $ref: "#/components/schemas/Case" },
                },
                example: [{ id: "c-1", status: "Open" }],
              },
            },
          },
        },
      },
    },
    "/v1/cases": {
      post: {
        operationId: "OpenCase",
        responses: {
          "201": {
            description: "Created",
            content: {
              "application/json": {
                schema: { $ref: "#/components/schemas/Case" },
                examples: {
                  opened: { $ref: "#/components/examples/OpenedCase" },
                },
              },
            },
          },
        },
      },
    },
  },
  components: {
    examples: {
      OpenedCase: { value: { id: "c-2", status: "Open" } },
    },
    schemas: {
      Case: {
        type: "object",
        required: ["id", "status"],
        properties: {
          id: { type: "string", format: "uuid" },
          status: { enum: ["Open", "Closed"] },
          title: { type: "string", examples: ["Call the patient"] },
          priority: { type: ["null", "integer"], minimum: 1 },
          score: { type: "number" },
          dueDate: { type: "string", format: "date" },
          urgent: { type: "boolean", default: false },
          tags: { type: "array", items: { type: "string" } },
          owner: {
            allOf: [
              { type: "object", properties: { id: { type: "string" } } },
              { properties: { name: { type: "string", example: "Cora" } } },
            ],
          },
          contact: {
            oneOf: [{ type: "string", format: "email" }, { type: "null" }],
          },
          kind: { const: "case" },
          note: { type: "null" },
        },
      },
    },
  },
};

describe("exampleFromSchema", () => {
  it("prefers the schema's own example, then const, default and enum, else derives one from the type", () => {
    expect(
      exampleFromSchema(document, { $ref: "#/components/schemas/Case" }),
    ).toEqual({
      id: "00000000-0000-4000-8000-000000000001",
      status: "Open",
      title: "Call the patient",
      priority: 1,
      score: 1,
      dueDate: "2026-01-15",
      urgent: false,
      tags: ["string"],
      owner: { id: "string", name: "Cora" },
      contact: "user@example.com",
      kind: "case",
      note: null,
    });
  });

  it("stops on a schema that refers to itself", () => {
    const recursive: JsonObject = {
      components: {
        schemas: {
          Node: {
            type: "object",
            properties: { child: { $ref: "#/components/schemas/Node" } },
          },
        },
      },
    };

    expect(
      JSON.stringify(
        exampleFromSchema(recursive, { $ref: "#/components/schemas/Node" }),
      ),
    ).toContain("null");
  });
});

describe("exampleFromMediaType", () => {
  it("prefers the media type's example, then its named examples, then the schema's", () => {
    const content = (path: string, method: string, status: string) =>
      (
        (
          ((document.paths as JsonObject)[path] as JsonObject)[
            method
          ] as JsonObject
        ).responses as JsonObject
      )[status] as JsonObject;

    const media = (path: string, method: string, status: string) =>
      (content(path, method, status).content as JsonObject)[
        "application/json"
      ] as JsonObject;

    expect(
      exampleFromMediaType(document, media("/v1/cases/search", "get", "200")),
    ).toEqual([{ id: "c-1", status: "Open" }]);
    expect(
      exampleFromMediaType(document, media("/v1/cases", "post", "201")),
    ).toEqual({
      id: "c-2",
      status: "Open",
    });
  });
});

describe("renderMswHandlers", () => {
  const source = renderMswHandlers({
    name: "care-management",
    document,
    typesModule: "@/shared/api/generated/care-management",
  });

  it("answers every operation on the BFF route with its lowest 2xx response", () => {
    expect(source).toContain(
      'http.get("/api/care-management/v1/cases/:caseId", ({ request }) => rejectWithoutCsrfHeader(request) ?? HttpResponse.json(careManagementExamples.GetCase, { status: 200 })),',
    );
    expect(source).toContain(
      'http.delete("/api/care-management/v1/cases/:caseId", ({ request }) => rejectWithoutCsrfHeader(request) ?? new HttpResponse(null, { status: 204 })),',
    );
    expect(source).toContain(
      'HttpResponse.json(careManagementExamples["GET /v1/cases/search"], { status: 200 })',
    );
  });

  it("checks every example against the generated response type", () => {
    expect(source).toContain(
      'satisfies paths["/v1/cases"]["post"]["responses"][201]["content"]["application/json"]',
    );
  });

  it("lists literal routes before parameterized ones, as MSW answers with the first match", () => {
    const order = [
      '/api/care-management/v1/cases"',
      "/api/care-management/v1/cases/search",
      "/api/care-management/v1/cases/:caseId",
    ].map((route) => source.indexOf(route));

    expect(order.every((index) => index >= 0)).toBe(true);
    expect([...order].sort((a, b) => a - b)).toEqual(order);
  });

  it("names the exports after the context", () => {
    expect(source).toContain("export const careManagementExamples = {");
    expect(source).toContain("export const careManagementHandlers = [");
  });
});

describe("toIdentifier", () => {
  it("turns a kebab-case context name into camelCase", () => {
    expect(toIdentifier("care-management")).toBe("careManagement");
    expect(toIdentifier("audit")).toBe("audit");
  });
});
