// Test-only: an MSW fake of the audit API on the BFF route (/api/audit/v1/audit-records...), over a synthetic log. Its
// rules are written out from docs/architecture/audit-log.md §6, not imported from the screen: the list newest first
// (occurredAt, then sequence), filters combined with AND, `from` and `to` included, cursor paging with `pageSize` 1 to
// 100 (default 25); one record with its payload or a 404; the verification as set; the export of one case's records in
// sequence order as a CSV attachment, a 400 without a valid caseId.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import { intactChain } from "@/features/audit/testing/audit-fixtures";
import type {
  AuditRecordResponse,
  PagedResponseOfAuditRecordSummary,
  VerifyAuditChainResponse,
} from "@/shared/api/generated/audit";
import { summaryOf } from "@/features/audit/testing/audit-fixtures";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

export type AuditEndpoint = "list" | "detail" | "verify" | "export";

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The CSV columns of the export, in the API's order (contracts/openapi/audit.v1.json, the export's example). */
export const auditCsvHeader =
  "sequence,recordId,eventId,eventType,eventVersion,source,occurredAt,recordedAt,subjectType,subjectId,caseId,actorId,traceId,payload,hashVersion,previousHash,hash";

function csvCell(value: string | number | null): string {
  const text = value === null ? "" : String(value);
  return /[",\r\n]/.test(text) ? `"${text.replaceAll('"', '""')}"` : text;
}

/** The export's CSV of these records: a header row, then one row per record, CRLF line ends (RFC 4180). */
export function auditCsv(records: readonly AuditRecordResponse[]): string {
  const rows = records.map((record) =>
    [
      record.sequence,
      record.id,
      record.eventId,
      record.eventType,
      record.eventVersion,
      record.source,
      record.occurredAt,
      record.recordedAt,
      record.subjectType,
      record.subjectId,
      record.caseId,
      record.actorId,
      record.traceId,
      JSON.stringify(record.payload),
      record.hashVersion,
      record.previousHash,
      record.hash,
    ]
      .map(csvCell)
      .join(","),
  );
  return [auditCsvHeader, ...rows].map((row) => `${row}\r\n`).join("");
}

function validation(field: string, message: string): Response {
  return problemResponse(400, {
    title: "One or more validation errors occurred.",
    errors: { [field]: [message] },
  });
}

function newestFirst(a: AuditRecordResponse, b: AuditRecordResponse): number {
  return (
    Date.parse(b.occurredAt) - Date.parse(a.occurredAt) ||
    Number(b.sequence) - Number(a.sequence)
  );
}

/**
 * A fake of the audit API for one test (`server.use(...fake.handlers())`): its records and its verification can change
 * between reads, an endpoint can fail with a status (`fake.failures.verify = 503`), and every request is recorded.
 */
export class AuditApiFake {
  records: AuditRecordResponse[];
  verification: VerifyAuditChainResponse;
  readonly requests: URL[] = [];
  failures: Partial<Record<AuditEndpoint, number>> = {};

  constructor(
    records: AuditRecordResponse[] = [],
    verification?: VerifyAuditChainResponse,
  ) {
    this.records = records;
    this.verification = verification ?? intactChain(records);
  }

  /** The requests made to one endpoint, in order. */
  requestsTo(endpoint: AuditEndpoint): URL[] {
    return this.requests.filter((url) => endpointOf(url) === endpoint);
  }

  private list(url: URL): Response {
    const query = url.searchParams;
    for (const field of ["caseId", "actorId", "subjectId"]) {
      const value = query.get(field);
      if (value !== null && !uuid.test(value)) {
        return validation(field, `The ${field} must be a UUID.`);
      }
    }
    const eventType = query.get("eventType");
    if (
      eventType !== null &&
      !/^carebridge\.[a-z-]+\.[a-z-]+$/.test(eventType)
    ) {
      return validation(
        "eventType",
        "The eventType must be a contract type name: carebridge.<context>.<event>.",
      );
    }
    const from = query.get("from");
    const to = query.get("to");
    if (from !== null && to !== null && Date.parse(to) < Date.parse(from)) {
      return validation("to", "The to must not be before from.");
    }
    const pageSize = Number(query.get("pageSize") ?? "25");
    if (!Number.isInteger(pageSize) || pageSize < 1 || pageSize > 100) {
      return validation("pageSize", "The pageSize must be from 1 to 100.");
    }
    const offset = Number(query.get("cursor") ?? "0");
    const matching = this.records
      .filter(
        (record) =>
          (query.get("caseId") === null ||
            record.caseId === query.get("caseId")) &&
          (query.get("actorId") === null ||
            record.actorId === query.get("actorId")) &&
          (eventType === null || record.eventType === eventType) &&
          (query.get("subjectType") === null ||
            record.subjectType === query.get("subjectType")) &&
          (query.get("subjectId") === null ||
            record.subjectId === query.get("subjectId")) &&
          (from === null ||
            Date.parse(record.occurredAt) >= Date.parse(from)) &&
          (to === null || Date.parse(record.occurredAt) <= Date.parse(to)),
      )
      .sort(newestFirst);
    const hasMore = offset + pageSize < matching.length;
    return HttpResponse.json({
      items: matching.slice(offset, offset + pageSize).map(summaryOf),
      nextCursor: hasMore ? String(offset + pageSize) : null,
      hasMore,
    } satisfies PagedResponseOfAuditRecordSummary);
  }

  private export(url: URL): Response {
    const caseId = url.searchParams.get("caseId");
    if (caseId === null || !uuid.test(caseId)) {
      return validation("caseId", "The caseId must not be empty.");
    }
    const records = this.records
      .filter((record) => record.caseId === caseId)
      .sort((a, b) => Number(a.sequence) - Number(b.sequence));
    const fileName = `audit-trail-${caseId}.csv`;
    return new HttpResponse(auditCsv(records), {
      headers: {
        "Content-Type": "text/csv; charset=utf-8",
        "Content-Disposition": `attachment; filename=${fileName}; filename*=UTF-8''${fileName}`,
      },
    });
  }

  private answer(url: URL): Response {
    const endpoint = endpointOf(url);
    const failure = this.failures[endpoint];
    if (failure !== undefined) {
      return problemResponse(failure, {
        title: failure >= 500 ? "Service unavailable" : "Error",
      });
    }
    switch (endpoint) {
      case "list":
        return this.list(url);
      case "verify":
        return HttpResponse.json(this.verification);
      case "export":
        return this.export(url);
      case "detail": {
        const id = url.pathname.split("/").at(-1);
        const record = this.records.find((candidate) => candidate.id === id);
        return record === undefined
          ? problemResponse(404, {
              title: "Not Found",
              detail: `Audit record ${String(id)} was not found.`,
            })
          : HttpResponse.json(record);
      }
    }
  }

  handlers(): HttpHandler[] {
    // A string path would read the colon of `audit-records:verify` as a path parameter: regular expressions instead.
    return [/\/api\/audit\/v1\/audit-records(?::verify|:export|\/[^/]+)?$/].map(
      (path) =>
        http.get(path, ({ request }) => {
          const rejected = rejectWithoutCsrfHeader(request);
          if (rejected !== undefined) {
            return rejected;
          }
          const url = new URL(request.url);
          this.requests.push(url);
          return this.answer(url);
        }),
    );
  }
}

function endpointOf(url: URL): AuditEndpoint {
  if (url.pathname.endsWith(":verify")) {
    return "verify";
  }
  if (url.pathname.endsWith(":export")) {
    return "export";
  }
  return url.pathname.endsWith("/audit-records") ? "list" : "detail";
}

/** The default handlers (src/test/msw/handlers.ts): an empty log, which verifies as intact with no records. */
export const auditHandlers: HttpHandler[] = new AuditApiFake().handlers();
