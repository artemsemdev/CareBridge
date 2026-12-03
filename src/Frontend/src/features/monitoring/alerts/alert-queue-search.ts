import * as z from "zod/mini";
import { unresolvedStatuses } from "@/features/monitoring/api/alerts";
import type { AlertListParams } from "@/features/monitoring/api/alerts";
import type {
  AlertStatus,
  AlertType,
  Severity,
} from "@/shared/api/generated/monitoring";

/**
 * The values of each filter, in the order the filters show them. They are the API's enums
 * (`contracts/openapi/monitoring.v1.json`); `alert-queue-search.test.ts` fails when the API adds or removes one.
 */
export const alertStatuses = [
  "open",
  "acknowledged",
  "resolved",
] as const satisfies readonly AlertStatus[];

/** Most severe first, as the queue sorts. */
export const alertSeverities = [
  "critical",
  "high",
  "medium",
  "low",
] as const satisfies readonly Severity[];

export const alertTypes = [
  "threshold",
  "trend",
  "missedMilestone",
] as const satisfies readonly AlertType[];

export const alertStatusLabels: Record<AlertStatus, string> = {
  open: "Open",
  acknowledged: "Acknowledged",
  resolved: "Resolved",
};

export const alertTypeLabels: Record<AlertType, string> = {
  threshold: "Abnormal reading",
  trend: "Trend",
  missedMilestone: "Missed milestone",
};

/** The statuses the queue shows without a `status` param: the alerts that still need someone. */
export const defaultAlertStatuses: readonly AlertStatus[] = unresolvedStatuses;

/** The known values of a comma-separated param, each once, in the filter's order. */
function parseList<Value extends string>(
  values: readonly Value[],
  text: string | undefined,
): Value[] {
  const requested = new Set((text ?? "").split(","));
  return values.filter((value) => requested.has(value));
}

/** A list as a comma-separated param in the filter's order, or `undefined` (left out of the address) when empty. */
function formatList<Value extends string>(
  values: readonly Value[],
  chosen: readonly Value[],
): string | undefined {
  const text = values.filter((value) => chosen.includes(value)).join(",");
  return text === "" ? undefined : text;
}

export const parseStatuses = (text: string | undefined): AlertStatus[] => {
  const statuses = parseList(alertStatuses, text);
  return statuses.length === 0 ? [...defaultAlertStatuses] : statuses;
};

/** The `status` param: left out for the default view (open and acknowledged) and for none at all. */
export function formatStatuses(
  statuses: readonly AlertStatus[],
): string | undefined {
  const text = formatList(alertStatuses, statuses);
  return text === formatList(alertStatuses, defaultAlertStatuses)
    ? undefined
    : text;
}

export const parseSeverities = (text: string | undefined): Severity[] =>
  parseList(alertSeverities, text);
export const formatSeverities = (values: readonly Severity[]) =>
  formatList(alertSeverities, values);
export const parseTypes = (text: string | undefined): AlertType[] =>
  parseList(alertTypes, text);
export const formatTypes = (values: readonly AlertType[]) =>
  formatList(alertTypes, values);

const guidPattern =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** A comma-separated list param, normalized by `format(parse(value))`; dropped when invalid or empty. */
function listParam(normalize: (value: string) => string | undefined) {
  return z.catch(
    z.optional(z.pipe(z.string(), z.transform(normalize))),
    undefined,
  );
}

/**
 * The search params of `/alerts`: the queue's filters are the address, so a link (the case page's "View in alert
 * queue"), a bookmark or a reload shows the same queue (`/alerts?severity=critical,high&escalated=true`). The router
 * parses the query string, then this schema validates it; an invalid value falls back to "no filter" and the router
 * writes the corrected address back, as on the case list.
 *
 * - `status`: comma-separated `AlertStatus` values. Without it the queue shows open and acknowledged alerts, the ones
 *   that still need someone; choosing exactly those leaves the param out again.
 * - `severity`, `type`: comma-separated `Severity` and `AlertType` values; without them, every value.
 * - `escalated`: `true` (only escalated alerts) or `false` (none); without it, both.
 * - `caseId`: one case's alerts (a GUID, lower-cased).
 *
 * The order is not a param: the API always sorts in triage order (severity, then age). The pages are not either: the
 * cursor is opaque and forward-only, so "Load more" appends and a reload starts again at the first page.
 */
export const alertQueueSearchSchema = z.object({
  status: listParam((value) => formatStatuses(parseStatuses(value))),
  severity: listParam((value) => formatSeverities(parseSeverities(value))),
  type: listParam((value) => formatTypes(parseTypes(value))),
  escalated: z.catch(z.optional(z.boolean()), undefined),
  caseId: z.catch(
    z.optional(
      z.pipe(
        z.string().check(z.regex(guidPattern)),
        z.transform((value) => value.toLowerCase()),
      ),
    ),
    undefined,
  ),
});

/** The validated search params of `/alerts`, as `useSearch` returns them. */
export type AlertQueueSearch = z.output<typeof alertQueueSearchSchema>;

/** The API's query for the address's search params; the filters that are not set are left out. */
export function toAlertListParams(search: AlertQueueSearch): AlertListParams {
  const params: AlertListParams = { status: parseStatuses(search.status) };
  const severity = parseSeverities(search.severity);
  if (severity.length > 0) {
    params.severity = severity;
  }
  const type = parseTypes(search.type);
  if (type.length > 0) {
    params.type = type;
  }
  if (search.escalated !== undefined) {
    params.escalated = search.escalated;
  }
  if (search.caseId !== undefined) {
    params.caseId = search.caseId;
  }
  return params;
}

/** No filter at all: what "Clear filters" sets (the default view). */
export const noAlertFilters = {
  status: undefined,
  severity: undefined,
  type: undefined,
  escalated: undefined,
  caseId: undefined,
} as const satisfies Record<keyof AlertQueueSearch, undefined>;

/** True when the queue shows anything but the default view. */
export function hasAlertFilters(search: AlertQueueSearch): boolean {
  return (Object.keys(noAlertFilters) as (keyof AlertQueueSearch)[]).some(
    (key) => search[key] !== undefined,
  );
}
