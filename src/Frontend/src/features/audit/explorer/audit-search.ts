import * as z from "zod/mini";
import { auditEventTypes } from "@/features/audit/explorer/audit-event-types";

/** A UUID as the API's ids are written (any version, hyphens), any case. */
export const uuidPattern =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const isoDatePattern = /^\d{4}-\d{2}-\d{2}$/;

/** A UUID param, lower-cased; anything else is dropped. */
const uuidParam = z.catch(
  z.optional(
    z.pipe(
      z.string().check(z.regex(uuidPattern)),
      z.transform((value) => value.toLowerCase()),
    ),
  ),
  undefined,
);

/** A calendar date param (`2026-12-01`) that is a real date, else dropped. */
const dateParam = z.catch(
  z.optional(
    z.string().check(
      z.regex(isoDatePattern),
      z.refine((value) => !Number.isNaN(Date.parse(value))),
    ),
  ),
  undefined,
);

/**
 * The search params of `/audit` (#88): the explorer's filters and the record open in the detail sheet, so a link, a
 * bookmark or a reload shows the same records. An invalid value is dropped, never an error page.
 *
 * - `caseId`, `actorId`: ids (the case; the user who acted, as events carry users), lower-cased.
 * - `eventType`: one of the recorded event types (`carebridge.monitoring.alert-raised`).
 * - `from`, `to`: UTC calendar dates, both included.
 * - `record`: the record open in the detail sheet (`/audit?record=<id>`).
 *
 * The pages are not in the address: the API pages with an opaque cursor ("Load more").
 */
export const auditSearchSchema = z.object({
  caseId: uuidParam,
  actorId: uuidParam,
  eventType: z.catch(z.optional(z.enum(auditEventTypes)), undefined),
  from: dateParam,
  to: dateParam,
  record: uuidParam,
});

export type AuditSearch = z.output<typeof auditSearchSchema>;

/** The list's filters as the API takes them (`GET /v1/audit-records`), and as its query key holds them. */
export interface AuditRecordFilters {
  caseId?: string;
  actorId?: string;
  eventType?: string;
  /** RFC 3339 instants: the first and the last microsecond of the UTC days chosen. */
  from?: string;
  to?: string;
}

/** The API's filters for the address's search params; filters that are not set are left out. */
export function toAuditRecordFilters(search: AuditSearch): AuditRecordFilters {
  const filters: AuditRecordFilters = {};
  if (search.caseId !== undefined) {
    filters.caseId = search.caseId;
  }
  if (search.actorId !== undefined) {
    filters.actorId = search.actorId;
  }
  if (search.eventType !== undefined) {
    filters.eventType = search.eventType;
  }
  if (search.from !== undefined) {
    filters.from = `${search.from}T00:00:00Z`;
  }
  if (search.to !== undefined) {
    filters.to = `${search.to}T23:59:59.999999Z`;
  }
  return filters;
}

/** True when any filter is set (the record open in the sheet is not a filter). */
export function hasAuditFilters(search: AuditSearch): boolean {
  return Object.keys(toAuditRecordFilters(search)).length > 0;
}

/** Every filter cleared, for "Clear filters". */
export const noAuditFilters = {
  caseId: undefined,
  actorId: undefined,
  eventType: undefined,
  from: undefined,
  to: undefined,
} as const satisfies Partial<AuditSearch>;
