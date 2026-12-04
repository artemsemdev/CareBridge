// Test-only: MSW handlers that behave like the Coordination API's task endpoints on the BFF route
// (/api/coordination/v1/tasks...), over synthetic tasks. The rules (the state machine, the assignment rules, the queue
// order, the filters, ETags and If-Match, the summary, idempotent creation) are written out here from the coordination
// README ("Lifecycle", "SLA due dates", "API"), not imported from the screen, so the tests check the screen against an
// independent copy.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import type {
  CareTaskStatus,
  PagedResponseOfTaskResponse,
  TaskPriority,
  TaskResponse,
  TaskSummaryResponse,
} from "@/shared/api/generated/coordination";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

type Action = "start" | "complete" | "defer" | "reopen" | "cancel";

/** The README's state machine: the status an action leads to from a status, or `undefined` when refused (`409`). */
const transitions: Record<
  Action,
  Partial<Record<CareTaskStatus, CareTaskStatus>>
> = {
  start: { open: "inProgress" },
  complete: { inProgress: "completed" },
  defer: { open: "deferred", inProgress: "deferred" },
  reopen: { inProgress: "open", deferred: "open" },
  cancel: { open: "canceled", inProgress: "canceled", deferred: "canceled" },
};

const priorityRank: Record<TaskPriority, number> = {
  low: 0,
  medium: 1,
  high: 2,
  urgent: 3,
};

const slaMinutes: Record<TaskPriority, number> = {
  urgent: 60,
  high: 240,
  medium: 1440,
  low: 4320,
};

/** The "due soon" window of `tasks:summarize` (`DueSoonWindow`, 4 hours). */
const dueSoonMs = 4 * 60 * 60_000;

/** The queue's order: due date ascending, then priority descending, then id. */
function queueOrder(a: TaskResponse, b: TaskResponse): number {
  return (
    Date.parse(a.dueAt) - Date.parse(b.dueAt) ||
    priorityRank[b.priority] - priorityRank[a.priority] ||
    a.id.localeCompare(b.id)
  );
}

function isActive(task: TaskResponse): boolean {
  return task.status !== "completed" && task.status !== "canceled";
}

function isOverdue(task: TaskResponse, now: number): boolean {
  return isActive(task) && Date.parse(task.dueAt) <= now;
}

/** One change request the fake received. */
export interface TaskCall {
  id: string;
  action: Action | "assign";
  ifMatch: string | null;
  body?: unknown;
}

/**
 * A stateful fake of the task API for one test (`server.use(...fake.handlers())`). Each task has a version, its
 * `etag` (`"1"`, `"2"`, ...): a change bumps it, `changeElsewhere` bumps it as a colleague's change would. `actor` is
 * the signed-in user's subject (`me`). The clock is `Date.now()`, so a test's fake clock moves the SLAs. Every request
 * is recorded.
 */
export class TaskApiFake {
  tasks: TaskResponse[];
  readonly listRequests: URL[] = [];
  readonly calls: TaskCall[] = [];
  readonly createCalls: { body: unknown; idempotencyKey: string | null }[] = [];
  summaryRequests = 0;
  actor: string;
  private readonly replays = new Map<string, string>();

  constructor(
    tasks: readonly TaskResponse[] = [],
    actor = "synthetic-persona-cora",
  ) {
    this.tasks = tasks.map((task) => ({ ...task }));
    this.actor = actor;
  }

  get(id: string): TaskResponse | undefined {
    return this.tasks.find((task) => task.id === id);
  }

  /** A change someone else made: the task's version moves on, and `change` applies. */
  changeElsewhere(id: string, change: Partial<TaskResponse> = {}): void {
    const task = this.get(id);
    if (task !== undefined) {
      Object.assign(task, change, { etag: nextEtag(task.etag) });
    }
  }

  /** Adds a task, as the alert consumer creates one. */
  add(task: TaskResponse): void {
    this.tasks.push({ ...task });
  }

  handlers(): HttpHandler[] {
    // The custom methods have a colon in the path, which a string path would read as a parameter: they are matched
    // with regular expressions, and the id is read from the URL.
    return [
      http.get(/\/api\/coordination\/v1\/tasks:summarize$/, ({ request }) =>
        this.guard(request, () => {
          this.summaryRequests += 1;
          return HttpResponse.json(this.summarize(new URL(request.url)));
        }),
      ),
      http.post(
        /\/api\/coordination\/v1\/tasks\/[^/:]+:(start|complete|defer|reopen|cancel|assign)$/,
        async ({ request }) => {
          const [id = "", action = ""] = lastSegment(request).split(":");
          const body: unknown =
            action === "assign" ? await request.json() : undefined;
          return this.guard(request, () => {
            const call: TaskCall = {
              id,
              action: action as TaskCall["action"],
              ifMatch: request.headers.get("If-Match"),
              body,
            };
            this.calls.push(call);
            return this.change(call);
          });
        },
      ),
      http.get(/\/api\/coordination\/v1\/tasks\/[^/:]+$/, ({ request }) =>
        this.guard(request, () => {
          const task = this.get(lastSegment(request));
          return task === undefined
            ? problemResponse(404, { title: "Not Found" })
            : HttpResponse.json(this.read(task), {
                headers: { ETag: task.etag },
              });
        }),
      ),
      http.post("/api/coordination/v1/tasks", async ({ request }) => {
        const body = (await request.json()) as Record<string, unknown>;
        return this.guard(request, () =>
          this.create(body, request.headers.get("Idempotency-Key")),
        );
      }),
      http.get("/api/coordination/v1/tasks", ({ request }) =>
        this.guard(request, () => this.list(new URL(request.url))),
      ),
    ];
  }

  private guard(request: Request, answer: () => Response): Response {
    return rejectWithoutCsrfHeader(request) ?? answer();
  }

  /** The task as the API reads it: `overdue` computed now. */
  private read(task: TaskResponse): TaskResponse {
    return { ...task, overdue: isOverdue(task, Date.now()) };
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
    const assignee = query.get("assignee");
    const unassigned = query.get("unassigned");
    if (assignee !== null && unassigned !== null) {
      return problemResponse(400, {
        errors: { unassigned: ["Use assignee or unassigned, not both."] },
      });
    }
    const assigneeId = assignee === "me" ? this.actor : assignee;
    const statuses = query.getAll("status");
    const types = query.getAll("type");
    const priorities = query.getAll("priority");
    const caseId = query.get("caseId");
    const dueBefore = query.get("dueBefore");
    const overdue = query.get("overdue");
    const now = Date.now();
    const matching = this.tasks
      .filter(
        (task) =>
          (assigneeId === null || task.assigneeId === assigneeId) &&
          (unassigned === null ||
            (unassigned === "true") === (task.assigneeId === null)) &&
          (statuses.length === 0 || statuses.includes(task.status)) &&
          (types.length === 0 || types.includes(task.type)) &&
          (priorities.length === 0 || priorities.includes(task.priority)) &&
          (caseId === null || task.caseId === caseId) &&
          (dueBefore === null ||
            Date.parse(task.dueAt) < Date.parse(dueBefore)) &&
          (overdue === null || (overdue === "true") === isOverdue(task, now)),
      )
      .sort(queueOrder)
      .map((task) => this.read(task));
    const start = Number(query.get("cursor") ?? "0");
    const hasMore = start + pageSize < matching.length;
    return HttpResponse.json<PagedResponseOfTaskResponse>({
      items: matching.slice(start, start + pageSize),
      nextCursor: hasMore ? String(start + pageSize) : null,
      hasMore,
    });
  }

  /** A command under If-Match: `428`, `404`, `412`, `409` (status), `403` (assignment rule), else `200`. */
  private change(call: TaskCall): Response {
    if (call.ifMatch === null || call.ifMatch === "") {
      return problemResponse(428, { title: "Precondition Required" });
    }
    const task = this.get(call.id);
    if (task === undefined) {
      return problemResponse(404, { title: "Not Found" });
    }
    if (call.ifMatch !== task.etag) {
      return problemResponse(412, { title: "Precondition Failed" });
    }
    const now = new Date().toISOString();
    if (call.action === "assign") {
      return this.assign(task, call.body, now);
    }
    const target = transitions[call.action][task.status];
    if (target === undefined) {
      return problemResponse(409, {
        title: "Conflict",
        detail: `Task ${task.id} is ${task.status}; ${call.action} is not allowed in that status.`,
      });
    }
    if (
      call.action === "start" &&
      task.assigneeId !== null &&
      task.assigneeId !== this.actor
    ) {
      return problemResponse(403, {
        title: "Forbidden",
        detail: `Task ${task.id} is assigned to someone else. Reassign it before starting it.`,
      });
    }
    if (call.action === "complete" && task.assigneeId !== this.actor) {
      return problemResponse(403, {
        title: "Forbidden",
        detail: `Only the assignee completes task ${task.id}. Reassign it to complete it.`,
      });
    }
    const stamps: Record<Action, Partial<TaskResponse>> = {
      start: {
        startedAt: now,
        ...(task.assigneeId === null
          ? { assigneeId: this.actor, assignedAt: now }
          : {}),
      },
      complete: { completedAt: now, completedBy: this.actor },
      defer: { deferredAt: now },
      reopen: {},
      cancel: { canceledAt: now, canceledBy: this.actor },
    };
    Object.assign(task, stamps[call.action], {
      status: target,
      etag: nextEtag(task.etag),
    });
    return HttpResponse.json(this.read(task), { headers: { ETag: task.etag } });
  }

  private assign(task: TaskResponse, body: unknown, now: string): Response {
    const assigneeId = (body as { assigneeId?: unknown } | undefined)
      ?.assigneeId;
    if (typeof assigneeId !== "string" || !/^\S{1,256}$/.test(assigneeId)) {
      return problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors: {
          assigneeId: [
            "An assignee is 1 to 256 characters without white space.",
          ],
        },
      });
    }
    if (!isActive(task)) {
      return problemResponse(409, {
        title: "Conflict",
        detail: `Task ${task.id} is ${task.status}; assigning it is not allowed in that status.`,
      });
    }
    if (task.assigneeId !== assigneeId) {
      Object.assign(task, {
        assigneeId,
        assignedAt: now,
        etag: nextEtag(task.etag),
      });
    }
    return HttpResponse.json(this.read(task), { headers: { ETag: task.etag } });
  }

  private create(
    body: Record<string, unknown>,
    idempotencyKey: string | null,
  ): Response {
    this.createCalls.push({ body, idempotencyKey });
    if (idempotencyKey === null || idempotencyKey === "") {
      return problemResponse(400, { title: "Idempotency-Key required" });
    }
    const serialized = JSON.stringify(body);
    const replayed = this.replays.get(idempotencyKey);
    if (replayed !== undefined) {
      const [replayBody, id] = JSON.parse(replayed) as [string, string];
      const task = this.get(id);
      return replayBody === serialized && task !== undefined
        ? HttpResponse.json(this.read(task), { status: 201 })
        : problemResponse(422, { title: "Unprocessable Content" });
    }
    const title = typeof body.title === "string" ? body.title.trim() : "";
    if (title.length < 1 || title.length > 200) {
      return problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors: { title: ["A title is 1 to 200 characters."] },
      });
    }
    const priority = (body.priority ?? "medium") as TaskPriority;
    const now = Date.now();
    const task: TaskResponse = {
      id: `019ae1b0-0000-7000-9000-${String(this.tasks.length + 1).padStart(12, "0")}`,
      caseId: String(body.caseId),
      type: "manual",
      title,
      description: typeof body.description === "string" ? body.description : "",
      priority,
      status: "open",
      alertId: null,
      milestoneId: null,
      assigneeId: null,
      assignedAt: null,
      dueAt:
        typeof body.dueAt === "string"
          ? body.dueAt
          : new Date(now + slaMinutes[priority] * 60_000).toISOString(),
      overdue: false,
      openedAt: new Date(now).toISOString(),
      startedAt: null,
      deferredAt: null,
      completedAt: null,
      completedBy: null,
      canceledAt: null,
      canceledBy: null,
      etag: '"1"',
    };
    this.tasks.push(task);
    this.replays.set(idempotencyKey, JSON.stringify([serialized, task.id]));
    return HttpResponse.json(task, {
      status: 201,
      headers: { ETag: task.etag },
    });
  }

  private summarize(url: URL): TaskSummaryResponse {
    const assignee = url.searchParams.get("assignee");
    const caseId = url.searchParams.get("caseId");
    const assigneeId = assignee === "me" ? this.actor : assignee;
    const now = Date.now();
    const tasks = this.tasks.filter(
      (task) =>
        isActive(task) &&
        (assigneeId === null || task.assigneeId === assigneeId) &&
        (caseId === null || task.caseId === caseId),
    );
    const count = (predicate: (task: TaskResponse) => boolean) =>
      tasks.filter(predicate).length;
    return {
      open: count((task) => task.status === "open"),
      inProgress: count((task) => task.status === "inProgress"),
      deferred: count((task) => task.status === "deferred"),
      overdue: count((task) => isOverdue(task, now)),
      dueSoon: count(
        (task) =>
          !isOverdue(task, now) && Date.parse(task.dueAt) - now <= dueSoonMs,
      ),
      unassigned: count((task) => task.assigneeId === null),
    };
  }
}

/** The last path segment of a request: `{id}` or `{id}:start`. */
function lastSegment(request: Request): string {
  return new URL(request.url).pathname.split("/").at(-1) ?? "";
}

function nextEtag(etag: string): string {
  return `"${String(Number(etag.replaceAll('"', "")) + 1)}"`;
}

/** The default task handlers, for every test that does not serve its own fake: no tasks, the counters at zero. */
export const taskHandlers: HttpHandler[] = new TaskApiFake().handlers();
