// Renders the MSW request handlers of one context from its OpenAPI document: one handler per operation, answering
// with the operation's lowest 2xx response. The body is the OpenAPI example when the document has one (media type
// `example`/`examples`, then schema `example`/`examples`), otherwise a deterministic value derived from the schema.
import {
  asObject,
  httpMethods,
  isObject,
  resolveRef,
} from "./openapi-document.ts";
import type { JsonObject } from "./openapi-document.ts";

/** Values for string formats, so the derived examples look like real data and parse in the app. */
const stringFormatExamples: Readonly<Record<string, string>> = {
  uuid: "00000000-0000-4000-8000-000000000001",
  "date-time": "2026-01-15T09:30:00+00:00",
  date: "2026-01-15",
  time: "09:30:00",
  email: "user@example.com",
  uri: "https://example.com/",
  url: "https://example.com/",
};

/** Deeper than any CareBridge schema; stops a recursive schema from recursing forever. */
const maxDepth = 8;

function firstExample(value: JsonObject): { found: boolean; value?: unknown } {
  if ("example" in value) {
    return { found: true, value: value.example };
  }
  if (Array.isArray(value.examples) && value.examples.length > 0) {
    return { found: true, value: value.examples[0] };
  }
  return { found: false };
}

/** An example value for a JSON schema: its own example, const, default or first enum value, else one derived from its type. */
export function exampleFromSchema(
  document: JsonObject,
  schemaOrRef: unknown,
  depth = 0,
): unknown {
  const schema = asObject(resolveRef(document, schemaOrRef));
  if (depth > maxDepth) {
    return null;
  }
  const own = firstExample(schema);
  if (own.found) {
    return own.value;
  }
  if ("const" in schema) {
    return schema.const;
  }
  if ("default" in schema) {
    return schema.default;
  }
  if (Array.isArray(schema.enum) && schema.enum.length > 0) {
    return schema.enum[0];
  }
  if (Array.isArray(schema.allOf)) {
    return Object.assign(
      {},
      ...schema.allOf.map((part) =>
        asObject(exampleFromSchema(document, part, depth + 1)),
      ),
    ) as unknown;
  }
  const alternatives = Array.isArray(schema.oneOf)
    ? schema.oneOf
    : Array.isArray(schema.anyOf)
      ? schema.anyOf
      : undefined;
  if (alternatives !== undefined && alternatives.length > 0) {
    return exampleFromSchema(document, alternatives[0], depth + 1);
  }

  const types: unknown[] = Array.isArray(schema.type)
    ? schema.type
    : [schema.type ?? (isObject(schema.properties) ? "object" : undefined)];
  const type = types.find((candidate) => candidate !== "null") ?? types[0];
  switch (type) {
    case "object": {
      const properties = asObject(schema.properties);
      return Object.fromEntries(
        Object.entries(properties).map(([name, property]) => [
          name,
          exampleFromSchema(document, property, depth + 1),
        ]),
      );
    }
    case "array":
      return [exampleFromSchema(document, schema.items, depth + 1)];
    case "string":
      return typeof schema.format === "string"
        ? (stringFormatExamples[schema.format] ?? "string")
        : "string";
    case "integer":
    case "number":
      return typeof schema.minimum === "number" ? schema.minimum : 1;
    case "boolean":
      return true;
    default:
      return null;
  }
}

/** The example of a media type: its `example`, its first `examples` entry, else the schema's. */
export function exampleFromMediaType(
  document: JsonObject,
  mediaType: JsonObject,
): unknown {
  if ("example" in mediaType) {
    return mediaType.example;
  }
  const named = Object.values(asObject(mediaType.examples));
  if (named.length > 0) {
    return asObject(resolveRef(document, named[0])).value;
  }
  return exampleFromSchema(document, mediaType.schema);
}

interface RenderedOperation {
  path: string;
  method: (typeof httpMethods)[number];
  key: string;
  status: number;
  /** The JSON media type of the success response, when it has a body. */
  jsonMediaType?: string;
  example?: unknown;
}

function successResponse(
  document: JsonObject,
  operation: JsonObject,
): { status: number; response: JsonObject } | undefined {
  const statuses = Object.keys(asObject(operation.responses))
    .filter((status) => /^2\d\d$/.test(status))
    .sort();
  const status = statuses[0];
  if (status === undefined) {
    return undefined;
  }
  return {
    status: Number(status),
    response: asObject(
      resolveRef(document, asObject(operation.responses)[status]),
    ),
  };
}

function collectOperations(document: JsonObject): RenderedOperation[] {
  const operations: RenderedOperation[] = [];
  for (const [path, pathItem] of Object.entries(asObject(document.paths))) {
    for (const method of httpMethods) {
      const operation = asObject(
        resolveRef(document, asObject(pathItem)[method]),
      );
      const success = successResponse(document, operation);
      if (success === undefined) {
        continue;
      }
      const key =
        typeof operation.operationId === "string"
          ? operation.operationId
          : `${method.toUpperCase()} ${path}`;
      const content = asObject(success.response.content);
      const jsonMediaType =
        "application/json" in content
          ? "application/json"
          : Object.keys(content).find((type) => /[/+]json\b/i.test(type));
      operations.push(
        jsonMediaType === undefined
          ? { path, method, key, status: success.status }
          : {
              path,
              method,
              key,
              status: success.status,
              jsonMediaType,
              example: exampleFromMediaType(
                document,
                asObject(content[jsonMediaType]),
              ),
            },
      );
    }
  }
  const parameterCount = (path: string) => (path.match(/\{/g) ?? []).length;
  // Literal segments before parameters (/items/search before /items/{id}), as MSW answers with the first match.
  return operations.sort(
    (a, b) =>
      parameterCount(a.path) - parameterCount(b.path) ||
      a.path.localeCompare(b.path, "en") ||
      httpMethods.indexOf(a.method) - httpMethods.indexOf(b.method),
  );
}

/** `sample-context` → `sampleContext`. */
export function toIdentifier(name: string): string {
  return name.replace(/-([a-z0-9])/g, (_, letter: string) =>
    letter.toUpperCase(),
  );
}

function propertyAccess(object: string, key: string): string {
  return /^[A-Za-z_$][\w$]*$/.test(key)
    ? `${object}.${key}`
    : `${object}[${JSON.stringify(key)}]`;
}

/** `/v1/items/{itemId}` → `/v1/items/:itemId`, MSW's parameter syntax. */
function toMswPath(path: string): string {
  return path.replace(
    /\{([^}]+)\}/g,
    (_, name: string) => `:${name.replace(/\W/g, "_")}`,
  );
}

export interface MswHandlersInput {
  /** The context's kebab-case name. */
  name: string;
  /** The document, with paths already rebased (`rebasePaths`). */
  document: JsonObject;
  /** The module the `paths` type is imported from. */
  typesModule: string;
}

/** The TypeScript source of `<name>.handlers.ts`, before formatting. */
export function renderMswHandlers({
  name,
  document,
  typesModule,
}: MswHandlersInput): string {
  const identifier = toIdentifier(name);
  const examplesName = `${identifier}Examples`;
  const operations = collectOperations(document);

  const examples = operations
    .filter((operation) => operation.jsonMediaType !== undefined)
    .map(
      (operation) =>
        `  ${JSON.stringify(operation.key)}: ${JSON.stringify(operation.example ?? null, null, 2)} satisfies paths[${JSON.stringify(operation.path)}][${JSON.stringify(operation.method)}]["responses"][${String(operation.status)}]["content"][${JSON.stringify(operation.jsonMediaType)}],`,
    );

  const handlers = operations.map((operation) => {
    const url = JSON.stringify(`/api/${name}${toMswPath(operation.path)}`);
    const response =
      operation.jsonMediaType === undefined
        ? `new HttpResponse(null, { status: ${String(operation.status)} })`
        : `HttpResponse.json(${propertyAccess(examplesName, operation.key)}, { status: ${String(operation.status)} })`;
    return `  http.${operation.method}(${url}, ({ request }) => rejectWithoutCsrfHeader(request) ?? ${response}),`;
  });

  return [
    `import { http, HttpResponse } from "msw";`,
    ...(examples.length > 0
      ? [`import type { paths } from ${JSON.stringify(typesModule)};`]
      : []),
    `import { rejectWithoutCsrfHeader } from "@/shared/api/testing/bff";`,
    ``,
    `/** The example response bodies of ${name}, by operationId: assert against them, or override a handler with \`server.use(...)\`. */`,
    `export const ${examplesName} = {`,
    ...examples,
    `};`,
    ``,
    `/** One handler per ${name} operation, answering on the BFF route (\`/api/${name}/...\`) with its success example. */`,
    `export const ${identifier}Handlers = [`,
    ...handlers,
    `];`,
    ``,
  ].join("\n");
}
