// Test-only: MSW handlers that behave like the Monitoring API's alert endpoints on the BFF route
// (/api/monitoring/v1/alerts...), over synthetic alerts. The rules (the state machine, triage order, filters, ETags,
// If-Match, the batch's per-item outcomes, the counters and the escalation at the due time) are written out here from
// the monitoring README ("Alerts", "Triage API"), not imported from the screen, so the tests check the screen against an
// independent copy.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import type {
  AlertCounts,
  AlertResponse,
  AlertStatus,
  AlertSummaryResponse,
  BatchAcknowledgeAlertResult,
  PagedResponseOfAlertResponse,
  Severity,
} from "@/shared/api/generated/monitoring";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

const alertsUrl = "/api/monitoring/v1/alerts";

const severityRank: Record<Severity, number> = {
  low: 0,
  medium: 1,
  high: 2,
  critical: 3,
};

/** The README's state machine: the status an action leads to from a status, or `undefined` when refused (`409`). */
const transitions: Record<
  "acknowledge" | "resolve",
  Partial<Record<AlertStatus, AlertStatus>>
> = {
  acknowledge: { open: "acknowledged" },
  resolve: { open: "resolved", acknowledged: "resolved" },
};

/** Triage order: severity descending, then raised time ascending, then id. */
function triageOrder(a: AlertResponse, b: AlertResponse): number {
  return (
    severityRank[b.severity] - severityRank[a.severity] ||
    Date.parse(a.raisedAt) - Date.parse(b.raisedAt) ||
    a.id.localeCompare(b.id)
  );
}

function emptyCounts(): AlertCounts {
  return { low: 0, medium: 0, high: 0, critical: 0, total: 0 };
}

/** One triage request the fake received. */
export interface TriageCall {
  id: string;
  ifMatch: string | null;
  note?: unknown;
}

/**
 * A stateful fake of the alert API for one test (`server.use(...fake.handlers())`). Each alert has a version, its
 * `etag` (`"1"`, `"2"`, ...): a change bumps it, `changeElsewhere` bumps it as a colleague's change would. The time is
 * `Date.now()`, so a test's fake clock drives escalation: an Open Critical alert whose `escalationDueAt` has passed is
 * escalated when it is next read, as the API's scheduled message would have done. Every request is recorded.
 */
export class AlertApiFake {
  alerts: AlertResponse[];
  readonly listRequests: URL[] = [];
  readonly acknowledgeCalls: TriageCall[] = [];
  readonly resolveCalls: TriageCall[] = [];
  readonly batchCalls: unknown[] = [];
  summaryRequests = 0;
  /** The subject the fake records as the actor. */
  actor = "synthetic-persona-cora";

  constructor(alerts: readonly AlertResponse[] = []) {
    this.alerts = alerts.map((alert) => ({ ...alert }));
  }

  /** The alert with this id, as the fake holds it now. */
  get(id: string): AlertResponse | undefined {
    return this.alerts.find((alert) => alert.id === id);
  }

  /** A change someone else made: the alert's version moves on, and `change` applies. */
  changeElsewhere(id: string, change: Partial<AlertResponse> = {}): void {
    const alert = this.get(id);
    if (alert !== undefined) {
      Object.assign(alert, change, { etag: nextEtag(alert.etag) });
    }
  }

  /** Adds an alert, as the rules engine raises one. */
  raise(alert: AlertResponse): void {
    this.alerts.push({ ...alert });
  }

  handlers(): HttpHandler[] {
    // The custom methods (`alerts:summarize`, `{id}:acknowledge`) have a colon in the path, which a string path would
    // read as a parameter: they are matched with regular expressions, and the id is read from the URL.
    return [
      http.get(/\/api\/monitoring\/v1\/alerts:summarize$/, ({ request }) =>
        this.guard(request, () => {
          this.summaryRequests += 1;
          return HttpResponse.json(
            this.summarize(new URL(request.url).searchParams.get("caseId")),
          );
        }),
      ),
      http.post(
        /\/api\/monitoring\/v1\/alerts:batchAcknowledge$/,
        async ({ request }) => {
          const body = (await request.json()) as {
            items?: { id: string; etag: string }[] | null;
          };
          return this.guard(request, () => this.batch(body.items ?? []));
        },
      ),
      http.post(
        /\/api\/monitoring\/v1\/alerts\/[^/:]+:(acknowledge|resolve)$/,
        async ({ request }) => {
          const [id = "", action] = lastSegment(request).split(":");
          const body =
            action === "resolve"
              ? ((await request.json()) as { note?: unknown })
              : {};
          return this.guard(request, () => {
            const call = { id, ifMatch: request.headers.get("If-Match") };
            if (action === "acknowledge") {
              this.acknowledgeCalls.push(call);
              return this.change(call, "acknowledge");
            }
            this.resolveCalls.push({ ...call, note: body.note });
            return this.resolve({ ...call, note: body.note });
          });
        },
      ),
      http.get(/\/api\/monitoring\/v1\/alerts\/[^/:]+$/, ({ request }) =>
        this.guard(request, () => {
          const alert = this.get(lastSegment(request));
          return alert === undefined
            ? problemResponse(404, { title: "Not Found" })
            : HttpResponse.json(alert, { headers: { ETag: alert.etag } });
        }),
      ),
      http.get(alertsUrl, ({ request }) =>
        this.guard(request, () => this.list(new URL(request.url))),
      ),
    ];
  }

  private guard(request: Request, answer: () => Response): Response {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    this.escalateDue();
    return answer();
  }

  private escalateDue(): void {
    for (const alert of this.alerts) {
      if (
        alert.status === "open" &&
        alert.escalatedAt === null &&
        alert.escalationDueAt !== null &&
        Date.parse(alert.escalationDueAt) <= Date.now()
      ) {
        alert.escalatedAt = alert.escalationDueAt;
        alert.etag = nextEtag(alert.etag);
      }
    }
  }

  private list(url: URL): Response {
    this.listRequests.push(url);
    const query = url.searchParams;
    const pageSize = Number(query.get("pageSize") ?? "25");
    if (!Number.isInteger(pageSize) || pageSize < 1 || pageSize > 100) {
      return problemResponse(400, {
        errors: { pageSize: ["The page size must be from 1 to 100."] },
      });
    }
    const statuses = query.getAll("status");
    const severities = query.getAll("severity");
    const types = query.getAll("type");
    const caseId = query.get("caseId");
    const escalated = query.get("escalated");
    const matching = this.alerts
      .filter(
        (alert) =>
          (statuses.length === 0 || statuses.includes(alert.status)) &&
          (severities.length === 0 || severities.includes(alert.severity)) &&
          (types.length === 0 || types.includes(alert.type)) &&
          (caseId === null || alert.caseId === caseId) &&
          (escalated === null ||
            (escalated === "true") === (alert.escalatedAt !== null)),
      )
      .sort(triageOrder);
    const start = Number(query.get("cursor") ?? "0");
    const hasMore = start + pageSize < matching.length;
    return HttpResponse.json<PagedResponseOfAlertResponse>({
      items: matching.slice(start, start + pageSize),
      nextCursor: hasMore ? String(start + pageSize) : null,
      hasMore,
    });
  }

  /** Acknowledge or resolve under If-Match: `428`, `404`, `412` (with the current ETag), `409`, else `200`. */
  private change(
    { id, ifMatch }: TriageCall,
    action: "acknowledge" | "resolve",
    apply: (alert: AlertResponse) => void = () => undefined,
  ): Response {
    if (ifMatch === null || ifMatch === "") {
      return problemResponse(428, { title: "Precondition Required" });
    }
    const alert = this.get(id);
    if (alert === undefined) {
      return problemResponse(404, { title: "Not Found" });
    }
    if (ifMatch !== alert.etag) {
      return problemResponse(412, { title: "Precondition Failed" });
    }
    const target = transitions[action][alert.status];
    if (target === undefined) {
      return problemResponse(409, {
        title: "Conflict",
        detail: `Alert ${id} is ${alert.status}; ${action === "acknowledge" ? "acknowledging" : "resolving"} it is not allowed in that status.`,
      });
    }
    const now = new Date().toISOString();
    Object.assign(alert, {
      status: target,
      escalationDueAt: null,
      etag: nextEtag(alert.etag),
      ...(action === "acknowledge"
        ? { acknowledgedAt: now, acknowledgedBy: this.actor }
        : { resolvedAt: now, resolvedBy: this.actor }),
    });
    apply(alert);
    return HttpResponse.json(alert, { headers: { ETag: alert.etag } });
  }

  private resolve(call: TriageCall): Response {
    const note = typeof call.note === "string" ? call.note.trim() : "";
    if (note.length < 1 || note.length > 1000) {
      return problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors: { note: ["A resolution note is 1 to 1000 characters."] },
      });
    }
    return this.change(call, "resolve", (alert) => {
      alert.resolutionNote = note;
    });
  }

  private batch(items: readonly { id: string; etag: string }[]): Response {
    this.batchCalls.push(items);
    if (items.length < 1 || items.length > 100) {
      return problemResponse(400, {
        errors: { items: ["A batch has 1 to 100 alerts."] },
      });
    }
    const results = items.map((item): BatchAcknowledgeAlertResult => {
      const alert = this.get(item.id);
      if (alert === undefined) {
        return miss(item.id, "notFound", null, "The alert does not exist.");
      }
      if (alert.etag !== item.etag) {
        return miss(
          item.id,
          "preconditionFailed",
          alert.etag,
          "It changed since it was read.",
        );
      }
      if (alert.status !== "open") {
        return miss(
          item.id,
          "conflict",
          alert.etag,
          `It is ${alert.status} already.`,
        );
      }
      this.change({ id: item.id, ifMatch: item.etag }, "acknowledge");
      return {
        id: item.id,
        outcome: "acknowledged",
        etag: alert.etag,
        alert: { ...alert },
        detail: null,
      };
    });
    return HttpResponse.json({ results });
  }

  private summarize(caseId: string | null): AlertSummaryResponse {
    const summary = {
      open: emptyCounts(),
      acknowledged: emptyCounts(),
      escalated: 0,
    };
    for (const alert of this.alerts) {
      if (
        alert.status === "resolved" ||
        (caseId !== null && alert.caseId !== caseId)
      ) {
        continue;
      }
      const counts = summary[alert.status];
      counts[alert.severity] = Number(counts[alert.severity]) + 1;
      counts.total = Number(counts.total) + 1;
      if (alert.status === "open" && alert.escalatedAt !== null) {
        summary.escalated += 1;
      }
    }
    return summary;
  }
}

function miss(
  id: string,
  outcome: BatchAcknowledgeAlertResult["outcome"],
  etag: string | null,
  detail: string,
): BatchAcknowledgeAlertResult {
  return { id, outcome, etag, alert: null, detail };
}

/** The last path segment of a request: `{id}` or `{id}:acknowledge`. */
function lastSegment(request: Request): string {
  return new URL(request.url).pathname.split("/").at(-1) ?? "";
}

function nextEtag(etag: string): string {
  return `"${String(Number(etag.replaceAll('"', "")) + 1)}"`;
}

/**
 * The feature's default alert handlers, for every test that does not serve its own `AlertApiFake`: no alerts, and
 * counters at zero, so the sidebar shows no counter and the case page's alerts panel says there are none.
 */
export const alertHandlers: HttpHandler[] = new AlertApiFake().handlers();
