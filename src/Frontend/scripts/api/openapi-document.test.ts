// @vitest-environment node
import { describe, expect, it } from "vitest";
import {
  parseOpenApiDocument,
  rebasePaths,
  resolveRef,
} from "./openapi-document.ts";

describe("rebasePaths", () => {
  it("removes the service's prefix, which the BFF route replaces", () => {
    const rebased = rebasePaths(
      {
        openapi: "3.1.1",
        paths: { "/api/v1/cases": {}, "/api/v1/cases/{id}": {} },
      },
      "/api",
    );

    expect(Object.keys(rebased.paths as object)).toEqual([
      "/v1/cases",
      "/v1/cases/{id}",
    ]);
  });

  it("fails on a path the BFF could not route", () => {
    expect(() =>
      rebasePaths({ paths: { "/health/live": {} } }, "/api"),
    ).toThrow("/health/live does not start with the service path prefix /api/");
  });
});

describe("resolveRef", () => {
  const document = {
    components: {
      schemas: {
        Alias: { $ref: "#/components/schemas/Case" },
        Case: { type: "object" },
        "a/b": { type: "string" },
      },
    },
  };

  it("follows local references, through aliases and escaped segments", () => {
    expect(
      resolveRef(document, { $ref: "#/components/schemas/Alias" }),
    ).toEqual({
      type: "object",
    });
    expect(resolveRef(document, { $ref: "#/components/schemas/a~1b" })).toEqual(
      {
        type: "string",
      },
    );
  });

  it("fails on a missing, external or circular reference", () => {
    expect(() =>
      resolveRef(document, { $ref: "#/components/schemas/Missing" }),
    ).toThrow("$ref not found");
    expect(() => resolveRef(document, { $ref: "other.json#/x" })).toThrow(
      "Unsupported or circular $ref",
    );
    expect(() =>
      resolveRef({ a: { $ref: "#/b" }, b: { $ref: "#/a" } }, { $ref: "#/a" }),
    ).toThrow("Unsupported or circular $ref");
  });
});

describe("parseOpenApiDocument", () => {
  it("accepts an OpenAPI 3.x document", () => {
    expect(
      parseOpenApiDocument('{"openapi":"3.1.1","paths":{}}', "x.json"),
    ).toEqual({ openapi: "3.1.1", paths: {} });
  });

  it.each(['{"swagger":"2.0","paths":{}}', '{"openapi":"3.1.1"}', "[]"])(
    "rejects %s",
    (text) => {
      expect(() => parseOpenApiDocument(text, "x.json")).toThrow(
        "x.json is not an OpenAPI 3.x document with paths.",
      );
    },
  );
});
