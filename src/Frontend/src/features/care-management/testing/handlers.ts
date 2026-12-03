// Test-only: MSW handlers that behave like the Care Management API on the BFF route (/api/care-management/v1/...),
// over synthetic data. src/test/msw/handlers.ts registers `careManagementHandlers` before the generated handlers, so
// every test starts with them; a test changes the API for itself with `server.use(caseListHandler(cases), ...)`.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import {
  buildCaseResponse,
  caseOpenedFrom,
  sampleCaseload,
} from "@/features/care-management/testing/case-fixtures";
import type {
  CaseListItem,
  CaseResponse,
  OpenCaseRequest,
  PagedResponseOfCaseListItem,
} from "@/shared/api/generated/care-management";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

const casesUrl = "/api/care-management/v1/cases";

/** The API's default page size. */
const defaultPageSize = 25;

/**
 * `GET /v1/cases` over `cases` (in the API's order, newest discharge first): the status, discharge date and patient
 * reference filters, and cursor pagination (the cursor here is the index of the next item, as text; the API's is
 * opaque). `onRequest` sees every request URL, to assert the params the page sent.
 */
export function caseListHandler(
  cases: readonly CaseListItem[] = sampleCaseload,
  onRequest?: (url: URL) => void,
): HttpHandler {
  return http.get(casesUrl, ({ request }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    const url = new URL(request.url);
    onRequest?.(url);
    const { searchParams } = url;
    const statuses = searchParams.getAll("status");
    const from = searchParams.get("dischargedFrom");
    const to = searchParams.get("dischargedTo");
    const patientRef = searchParams.get("patientRef")?.toUpperCase();
    const matching = cases.filter(
      (item) =>
        (statuses.length === 0 || statuses.includes(item.status)) &&
        (from === null || item.dischargeDate >= from) &&
        (to === null || item.dischargeDate <= to) &&
        (patientRef === undefined || item.patientRef.startsWith(patientRef)),
    );
    const start = Number(searchParams.get("cursor") ?? "0");
    const pageSize = Number(searchParams.get("pageSize") ?? defaultPageSize);
    const items = matching.slice(start, start + pageSize);
    const hasMore = start + pageSize < matching.length;
    return HttpResponse.json<PagedResponseOfCaseListItem>({
      items,
      nextCursor: hasMore ? String(start + pageSize) : null,
      hasMore,
    });
  });
}

/** `GET /v1/cases/{id}`: the case from `cases` with that id, or `404`. */
export function caseDetailHandler(
  cases: readonly CaseResponse[] = [buildCaseResponse()],
): HttpHandler {
  return http.get(`${casesUrl}/:id`, ({ request, params }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    const found = cases.find((item) => item.id === params.id);
    return found === undefined
      ? problemResponse(404, {
          title: "Not Found",
          detail: `Case ${String(params.id)} does not exist.`,
        })
      : HttpResponse.json(found);
  });
}

export interface OpenCaseCall {
  body: OpenCaseRequest;
  idempotencyKey: string | null;
}

/**
 * `POST /v1/cases`: `201` with the case opened from the request (`caseOpenedFrom`), or what `respond` returns for a
 * call (an error, for example). `calls` collects each request body and its `Idempotency-Key`.
 */
export function openCaseHandler(
  calls: OpenCaseCall[] = [],
  respond?: (call: OpenCaseCall) => Response | undefined,
): HttpHandler {
  return http.post(casesUrl, async ({ request }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    const call: OpenCaseCall = {
      body: (await request.json()) as OpenCaseRequest,
      idempotencyKey: request.headers.get("Idempotency-Key"),
    };
    calls.push(call);
    const response = respond?.(call);
    if (response !== undefined) {
      return response;
    }
    const opened = caseOpenedFrom(call.body);
    return HttpResponse.json(opened, {
      status: 201,
      headers: {
        Location: `${casesUrl}/${opened.id}`,
        ETag: '"1"',
      },
    });
  });
}

/** The feature's default handlers: the sample caseload, its first case's detail, and intake. */
export const careManagementHandlers: HttpHandler[] = [
  caseListHandler(),
  caseDetailHandler(),
  openCaseHandler(),
];
