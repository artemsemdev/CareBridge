// Reading an OpenAPI 3.x document as plain JSON: just enough structure for the generator (scripts/api/generate.ts)
// and the MSW handler renderer (scripts/api/msw-handlers.ts). openapi-typescript validates the document itself.

export type JsonObject = Record<string, unknown>;

export function isObject(value: unknown): value is JsonObject {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

export function asObject(value: unknown): JsonObject {
  return isObject(value) ? value : {};
}

/** The HTTP methods an OpenAPI path item can hold, in the order the generated handlers list them. */
export const httpMethods = [
  "get",
  "put",
  "post",
  "delete",
  "options",
  "head",
  "patch",
  "trace",
] as const;

/** Follows a local `$ref` (`#/components/...`); external references are not used by the CareBridge documents. */
export function resolveRef(document: JsonObject, value: unknown): unknown {
  let current = value;
  const seen = new Set<string>();
  while (isObject(current) && typeof current.$ref === "string") {
    const ref = current.$ref;
    if (!ref.startsWith("#/") || seen.has(ref)) {
      throw new Error(`Unsupported or circular $ref: ${ref}`);
    }
    seen.add(ref);
    current = ref
      .slice(2)
      .split("/")
      .map((segment) => segment.replaceAll("~1", "/").replaceAll("~0", "~"))
      .reduce<unknown>((node, segment) => asObject(node)[segment], document);
    if (current === undefined) {
      throw new Error(`$ref not found: ${ref}`);
    }
  }
  return current;
}

/**
 * Returns a copy of the document whose paths no longer start with the service's own prefix (`/api`): the BFF serves
 * the context under `/api/<context>`, so the client's base URL supplies that part (ADR-018). Fails on a path outside
 * the prefix, which the BFF could not route.
 */
export function rebasePaths(
  document: JsonObject,
  servicePathPrefix: string,
): JsonObject {
  const paths = asObject(document.paths);
  const rebased: JsonObject = {};
  for (const [path, item] of Object.entries(paths)) {
    if (!path.startsWith(`${servicePathPrefix}/`)) {
      throw new Error(
        `Path ${path} does not start with the service path prefix ${servicePathPrefix}/.`,
      );
    }
    rebased[path.slice(servicePathPrefix.length)] = item;
  }
  return { ...document, paths: rebased };
}

/** Parses and checks the top level of an OpenAPI 3.x document. */
export function parseOpenApiDocument(text: string, source: string): JsonObject {
  const document: unknown = JSON.parse(text);
  if (
    !isObject(document) ||
    typeof document.openapi !== "string" ||
    !document.openapi.startsWith("3.") ||
    !isObject(document.paths)
  ) {
    throw new Error(`${source} is not an OpenAPI 3.x document with paths.`);
  }
  return document;
}
