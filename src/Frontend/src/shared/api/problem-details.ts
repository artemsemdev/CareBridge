/**
 * An RFC 9457 problem details object as the CareBridge APIs write it (`application/problem+json`,
 * docs/developer/api-conventions.md §5): the standard members, the `traceId` every problem carries, the `errors` map
 * of a validation problem (JSON property name → messages), and any other extension member.
 */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  instance?: string;
  /** The W3C trace id of the failed request: what the Aspire dashboard and Azure Monitor search by. */
  traceId?: string;
  /** Validation errors, keyed by JSON property name (`title`, `items[0].name`); `""` for the request as a whole. */
  errors?: Record<string, string[]>;
  [extension: string]: unknown;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function asString(value: unknown): string | undefined {
  return typeof value === "string" ? value : undefined;
}

/** The status as a number. The OpenAPI schema of .NET's ProblemDetails allows a numeric string as well. */
function asStatus(value: unknown): number | undefined {
  if (typeof value === "number" && Number.isInteger(value)) {
    return value;
  }
  if (typeof value === "string" && /^\d{3}$/.test(value)) {
    return Number(value);
  }
  return undefined;
}

/** Keeps the entries whose messages are strings; a single string becomes a one-message list. */
function asErrors(value: unknown): Record<string, string[]> | undefined {
  if (!isRecord(value)) {
    return undefined;
  }
  const errors: Record<string, string[]> = {};
  for (const [field, messages] of Object.entries(value)) {
    const strings = (Array.isArray(messages) ? messages : [messages]).filter(
      (message): message is string => typeof message === "string",
    );
    if (strings.length > 0) {
      errors[field] = strings;
    }
  }
  return errors;
}

/**
 * Reads a parsed JSON body as a problem details object. Returns `undefined` when the body is not an object or has
 * none of the RFC 9457 members. Members of the wrong type are dropped rather than trusted; extension members are kept.
 */
export function parseProblemDetails(body: unknown): ProblemDetails | undefined {
  if (!isRecord(body)) {
    return undefined;
  }
  const {
    type,
    title,
    status,
    detail,
    instance,
    traceId,
    errors,
    ...extensions
  } = body;
  const members = {
    type: asString(type),
    title: asString(title),
    status: asStatus(status),
    detail: asString(detail),
    instance: asString(instance),
    traceId: asString(traceId),
    errors: asErrors(errors),
  };
  const known = Object.fromEntries(
    Object.entries(members).filter(([, value]) => value !== undefined),
  );
  if (Object.keys(known).length === 0) {
    return undefined;
  }
  return { ...extensions, ...known };
}
