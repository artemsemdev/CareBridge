// Test-only: MSW handlers that behave like the Care Management API on the BFF route (/api/care-management/v1/...),
// over synthetic data. src/test/msw/handlers.ts registers `careManagementHandlers` before the generated handlers, so
// every test starts with them; a test changes the API for itself with `server.use(caseListHandler(cases), ...)`.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import {
  caseSorts,
  caseStatuses,
  parseCaseSort,
} from "@/features/care-management/cases/case-list-search";
import type { CaseSort } from "@/features/care-management/cases/case-list-search";
import {
  buildCarePlan,
  buildCaseResponse,
  carePlanSummaryOf,
  caseOpenedFrom,
  progressOf,
  sampleCaseload,
} from "@/features/care-management/testing/case-fixtures";
import type {
  CarePlanResponse,
  CaseListItem,
  CaseOutcome,
  CaseResponse,
  CaseStatus,
  MilestoneResponse,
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

/** The value of a list item that a sort field orders by: the status by its lifecycle rank, as the API does. */
function sortValue(
  item: CaseListItem,
  field: ReturnType<typeof parseCaseSort>["field"],
): string | number {
  return field === "status" ? caseStatuses.indexOf(item.status) : item[field];
}

/** `cases` in the order of a `sort` value: the sort field, then the id, both in the sort's direction. */
function sortCases(
  cases: readonly CaseListItem[],
  sort: CaseSort,
): CaseListItem[] {
  const { field, direction } = parseCaseSort(sort);
  const sign = direction === "ascending" ? 1 : -1;
  return [...cases].sort(
    (a, b) =>
      sign *
      (compare(sortValue(a, field), sortValue(b, field)) ||
        compare(a.id, b.id)),
  );
}

function compare<T extends string | number>(left: T, right: T): number {
  return left < right ? -1 : left > right ? 1 : 0;
}

/**
 * `GET /v1/cases` over `cases` (given in the API's default order, newest discharge first): the status, discharge date
 * and patient reference filters, the `sort` param (a request without one keeps the given order; an unknown one is a
 * `400` on `sort`, as the API answers), and cursor pagination (the cursor here is the index of the next item, as text;
 * the API's is opaque). `onRequest` sees every request URL, to assert the params the page sent.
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
    const sort = searchParams.get("sort");
    if (sort !== null && !caseSorts.some((known) => known === sort)) {
      return problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors: { sort: [`A sort is one of: ${caseSorts.join(", ")}.`] },
      });
    }
    const filtered = cases.filter(
      (item) =>
        (statuses.length === 0 || statuses.includes(item.status)) &&
        (from === null || item.dischargeDate >= from) &&
        (to === null || item.dischargeDate <= to) &&
        (patientRef === undefined || item.patientRef.startsWith(patientRef)),
    );
    const matching =
      sort === null ? filtered : sortCases(filtered, sort as CaseSort);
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

/** `GET /v1/cases/{id}`: the case from `cases` with that id and an ETag, or `404`. */
export function caseDetailHandler(
  cases: readonly CaseResponse[] = [buildCaseResponse()],
  etag = '"1"',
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
      : HttpResponse.json(found, { headers: { ETag: etag } });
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

/** `GET /v1/cases/{id}/care-plan`: the plan of `plans` whose `caseId` is the case's, with an ETag, or `404`. */
export function carePlanHandler(
  plans: readonly CarePlanResponse[] = [buildCarePlan()],
  etag = '"1"',
): HttpHandler {
  return http.get(`${casesUrl}/:id/care-plan`, ({ request, params }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    const found = plans.find((plan) => plan.caseId === params.id);
    return found === undefined
      ? problemResponse(404, {
          title: "Not Found",
          detail: `Case ${String(params.id)} has no care plan.`,
        })
      : HttpResponse.json(found, { headers: { ETag: etag } });
  });
}

/** One milestone change the fake received: what, on which milestone, over which version, and with which body. */
export interface MilestoneChangeCall {
  action: "complete" | "skip";
  milestoneId: string;
  ifMatch: string | null;
  body: unknown;
}

/** When the fake resolves a milestone or changes the case's status. */
const resolvedAt = "2026-12-03T10:00:00+00:00";

/** One status change the fake received: the request's body and the version it was made over. */
export interface CaseTransitionCall {
  ifMatch: string | null;
  body: { action?: string; reason?: string | null; outcome?: string | null };
}

/**
 * The case state machine as the API applies it (src/Contexts/CareManagement/README.md, "Case"): the status each action
 * leads to from each status. Written out here rather than imported from the screen, so the tests check the screen's
 * table against an independent one.
 */
const caseTransitions: Record<string, Partial<Record<string, CaseStatus>>> = {
  open: { close: "closed" },
  active: {
    putOnHold: "onHold",
    close: "closed",
    markReadmitted: "readmitted",
  },
  onHold: { resume: "active", close: "closed", markReadmitted: "readmitted" },
};

const closingOutcomes = [
  "goalsMet",
  "patientDeclined",
  "careTransferred",
  "lostToFollowUp",
  "administrativeClosure",
];

/** The `400` of a status change whose body does not fit its action, or `undefined` when it fits. */
function invalidTransitionBody({
  action,
  reason,
  outcome,
}: CaseTransitionCall["body"]): Response | undefined {
  const hasReason = (reason ?? "").trim() !== "";
  const hasOutcome = outcome !== undefined && outcome !== null;
  const errors: Record<string, string[]> = {};
  if (action === "putOnHold" ? !hasReason : hasReason) {
    errors.reason = ["A reason goes with putOnHold, and only with it."];
  }
  if (
    action === "close" ? !closingOutcomes.includes(outcome ?? "") : hasOutcome
  ) {
    errors.outcome = ["An outcome goes with close, and only with it."];
  }
  return Object.keys(errors).length === 0
    ? undefined
    : problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors,
      });
}

/**
 * A stateful fake of one case and its care plan, behaving like the API: `GET` the case (whose plan summary follows the
 * plan) and the plan, each with its own ETag; complete and skip a milestone under the plan's `If-Match` and change the
 * case's status under the case's (`428` without it, `412` for a stale one, `409` for a change the status no longer
 * allows, `400` for a body that does not fit). A milestone change bumps the plan's version and completes the plan once
 * every milestone is resolved; a status change bumps the case's version, and closing or readmitting cancels an active
 * or draft plan, bumping its version too. `calls` and `transitionCalls` record the changes; `respond` and
 * `respondToTransition` may answer one instead (an error, for example); `changeElsewhere()` and `changeCaseElsewhere()`
 * move a version on, as another user would.
 */
export class CarePlanApiFake {
  plan: CarePlanResponse;
  caseItem: CaseResponse;
  version = 1;
  caseVersion = 1;
  readonly calls: MilestoneChangeCall[] = [];
  readonly transitionCalls: CaseTransitionCall[] = [];
  respond: ((call: MilestoneChangeCall) => Response | undefined) | undefined;
  respondToTransition:
    ((call: CaseTransitionCall) => Response | undefined) | undefined;

  constructor(
    caseItem: CaseResponse = buildCaseResponse(),
    plan: CarePlanResponse = buildCarePlan({ caseId: caseItem.id }),
  ) {
    this.caseItem = caseItem;
    this.plan = plan;
  }

  get etag(): string {
    return `"${String(this.version)}"`;
  }

  get caseEtag(): string {
    return `"case-${String(this.caseVersion)}"`;
  }

  changeElsewhere(): void {
    this.version += 1;
  }

  changeCaseElsewhere(): void {
    this.caseVersion += 1;
  }

  handlers(): HttpHandler[] {
    const caseUrl = `${casesUrl}/${this.caseItem.id}`;
    return [
      http.get(caseUrl, ({ request }) => {
        return rejectWithoutCsrfHeader(request) ?? this.caseResponse();
      }),
      // `{id}:transition` is one path segment, so the route takes the segment and checks it.
      http.post(`${casesUrl}/:target`, async ({ request, params }) => {
        if (params.target !== `${this.caseItem.id}:transition`) {
          return undefined;
        }
        const rejected = rejectWithoutCsrfHeader(request);
        if (rejected !== undefined) {
          return rejected;
        }
        const call: CaseTransitionCall = {
          ifMatch: request.headers.get("If-Match"),
          body: (await request.json()) as CaseTransitionCall["body"],
        };
        this.transitionCalls.push(call);
        return this.respondToTransition?.(call) ?? this.transition(call);
      }),
      http.get(`${caseUrl}/care-plan`, ({ request }) => {
        return rejectWithoutCsrfHeader(request) ?? this.planResponse();
      }),
      http.post(
        `${caseUrl}/care-plan/milestones/:change`,
        async ({ request, params }) => {
          const rejected = rejectWithoutCsrfHeader(request);
          if (rejected !== undefined) {
            return rejected;
          }
          const [milestoneId = "", action] = String(params.change).split(":");
          if (action !== "complete" && action !== "skip") {
            return problemResponse(404);
          }
          const text = await request.text();
          const call: MilestoneChangeCall = {
            action,
            milestoneId,
            ifMatch: request.headers.get("If-Match"),
            body: text === "" ? undefined : (JSON.parse(text) as unknown),
          };
          this.calls.push(call);
          return this.respond?.(call) ?? this.change(call);
        },
      ),
    ];
  }

  private planResponse(): Response {
    return HttpResponse.json(this.plan, { headers: { ETag: this.etag } });
  }

  private caseResponse(): Response {
    return HttpResponse.json(
      { ...this.caseItem, carePlan: carePlanSummaryOf(this.plan) },
      { headers: { ETag: this.caseEtag } },
    );
  }

  private transition(call: CaseTransitionCall): Response {
    if (call.ifMatch === null || call.ifMatch === "") {
      return problemResponse(428, { title: "Precondition Required" });
    }
    const invalid = invalidTransitionBody(call.body);
    if (invalid !== undefined) {
      return invalid;
    }
    if (call.ifMatch !== this.caseEtag) {
      return problemResponse(412, {
        title: "Precondition Failed",
        detail: `Case ${this.caseItem.id} changed since the If-Match version was read.`,
      });
    }
    const { action = "", reason, outcome } = call.body;
    const from = this.caseItem.status;
    const to = caseTransitions[from]?.[action];
    if (to === undefined) {
      return problemResponse(409, {
        title: "Conflict",
        detail: `Case ${this.caseItem.id} is ${from}; ${action} is not allowed in that status.`,
      });
    }
    const ends = to === "closed" || to === "readmitted";
    this.caseItem = {
      ...this.caseItem,
      status: to,
      statusChangedAt: resolvedAt,
      holdReason: to === "onHold" ? (reason ?? null) : null,
      outcome: to === "closed" ? (outcome as CaseOutcome) : null,
      endedAt: ends ? resolvedAt : null,
    };
    if (
      ends &&
      (this.plan.status === "active" || this.plan.status === "draft")
    ) {
      this.plan = {
        ...this.plan,
        status: "canceled",
        endedAt: resolvedAt,
        cancellationReason:
          to === "closed"
            ? "The case was closed."
            : "The patient was readmitted.",
      };
      this.version += 1;
    }
    this.caseVersion += 1;
    return this.caseResponse();
  }

  private change(call: MilestoneChangeCall): Response {
    if (call.ifMatch === null || call.ifMatch === "") {
      return problemResponse(428, { title: "Precondition Required" });
    }
    const milestone = this.plan.milestones.find(
      (candidate) => candidate.id === call.milestoneId,
    );
    if (milestone === undefined) {
      return problemResponse(404, { title: "Not Found" });
    }
    // Completing a completed milestone changes nothing, so it succeeds over any version, as the API does.
    if (call.action === "complete" && milestone.status === "completed") {
      return this.planResponse();
    }
    if (call.ifMatch !== this.etag) {
      return problemResponse(412, {
        title: "Precondition Failed",
        detail: "The care plan changed since the If-Match version was read.",
      });
    }
    if (
      this.plan.status !== "active" ||
      (milestone.status !== "pending" && milestone.status !== "due")
    ) {
      return problemResponse(409, {
        title: "Conflict",
        detail: `A ${milestone.status} milestone cannot be changed.`,
      });
    }
    const reason = (call.body as { reason?: string } | undefined)?.reason;
    if (call.action === "skip" && (reason ?? "").trim() === "") {
      return problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors: { reason: ["A reason is required."] },
      });
    }
    const changed: MilestoneResponse =
      call.action === "complete"
        ? {
            ...milestone,
            status: "completed",
            resolvedAt,
            completedBy: { kind: "manual", referenceId: null },
          }
        : {
            ...milestone,
            status: "skipped",
            resolvedAt,
            skipReason: reason ?? null,
          };
    const milestones = this.plan.milestones.map((candidate) =>
      candidate.id === milestone.id ? changed : candidate,
    );
    const done = milestones.every(
      (candidate) =>
        candidate.status !== "pending" && candidate.status !== "due",
    );
    this.plan = {
      ...this.plan,
      milestones,
      progress: progressOf(milestones),
      ...(done ? { status: "completed", endedAt: resolvedAt } : {}),
    };
    this.version += 1;
    return this.planResponse();
  }
}

/** The feature's default handlers: the sample caseload, its first case's detail and care plan, and intake. */
export const careManagementHandlers: HttpHandler[] = [
  caseListHandler(),
  caseDetailHandler(),
  carePlanHandler(),
  openCaseHandler(),
];
