// Test-only: MSW handlers that behave like the Coordination API's appointment endpoints on the BFF route
// (/api/coordination/v1/appointments...), over synthetic appointments. The rules (the state machine, the start in the
// past, the missed check, the filters and order, ETags and If-Match, idempotent creation and its validation) are
// written out here from the coordination README ("Appointments", "API"), not imported from the screen.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import { missedGraceMinutes } from "@/features/coordination/testing/appointment-fixtures";
import type {
  AppointmentResponse,
  AppointmentStatus,
  AppointmentType,
  PagedResponseOfAppointmentResponse,
} from "@/shared/api/generated/coordination";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

type Action = "book" | "complete" | "cancel" | "markNoShow";

/** The README's state machine (the v0.6 one): the status an action leads to, or `undefined` when refused (`409`). */
const transitions: Record<
  Action,
  Partial<Record<AppointmentStatus, AppointmentStatus>>
> = {
  book: { proposed: "booked" },
  complete: { booked: "completed" },
  markNoShow: { booked: "noShow" },
  cancel: { proposed: "canceled", booked: "canceled" },
};

const appointmentTypes: readonly AppointmentType[] = [
  "followUp",
  "labWork",
  "specialist",
];

const minute = 60_000;
const day = 24 * 60 * minute;

/** One change request the fake received. */
export interface AppointmentCall {
  id: string;
  action: Action;
  ifMatch: string | null;
}

/** The `400` field errors of a new appointment, by the README's rules. */
function validationErrors(
  body: Record<string, unknown>,
  now: number,
): Record<string, string[]> {
  const errors: Record<string, string[]> = {};
  if (typeof body.caseId !== "string" || body.caseId === "") {
    errors.caseId = ["A case id is required."];
  }
  if (!appointmentTypes.includes(body.type as AppointmentType)) {
    errors.type = ["The type is followUp, labWork or specialist."];
  }
  const start =
    typeof body.scheduledAt === "string" ? Date.parse(body.scheduledAt) : NaN;
  if (Number.isNaN(start)) {
    errors.scheduledAt = ["A start time is required."];
  } else if (start <= now) {
    errors.scheduledAt = ["The start must be in the future."];
  } else if (start > now + 365 * day) {
    errors.scheduledAt = ["The start is at most 365 days ahead."];
  }
  const duration = body.durationMinutes ?? 30;
  if (
    typeof duration !== "number" ||
    !Number.isInteger(duration) ||
    duration < 5 ||
    duration > 480
  ) {
    errors.durationMinutes = ["The duration is 5 to 480 minutes."];
  }
  if (typeof body.location === "string" && body.location.trim().length > 200) {
    errors.location = ["The location is at most 200 characters."];
  }
  return errors;
}

/**
 * A stateful fake of the appointment API for one test (`server.use(...fake.handlers())`). Each appointment has a
 * version, its `etag`: a change bumps it, `changeElsewhere` bumps it as a colleague's change would. The clock is
 * `Date.now()`: a booked appointment past its `missedAfter` is reported missed when it is next read, as the scheduled
 * check would have done, and stays booked and overdue. Every request is recorded.
 */
export class AppointmentApiFake {
  appointments: AppointmentResponse[];
  readonly listRequests: URL[] = [];
  readonly calls: AppointmentCall[] = [];
  readonly createCalls: { body: unknown; idempotencyKey: string | null }[] = [];
  actor = "synthetic-persona-cora";
  private readonly replays = new Map<string, string>();

  constructor(appointments: readonly AppointmentResponse[] = []) {
    this.appointments = appointments.map((appointment) => ({ ...appointment }));
  }

  get(id: string): AppointmentResponse | undefined {
    return this.appointments.find((appointment) => appointment.id === id);
  }

  changeElsewhere(id: string, change: Partial<AppointmentResponse> = {}): void {
    const appointment = this.get(id);
    if (appointment !== undefined) {
      Object.assign(appointment, change, {
        etag: nextEtag(appointment.etag),
      });
    }
  }

  handlers(): HttpHandler[] {
    return [
      http.post(
        /\/api\/coordination\/v1\/appointments\/[^/:]+:(book|complete|cancel|markNoShow)$/,
        ({ request }) =>
          this.guard(request, () => {
            const [id = "", action = ""] = lastSegment(request).split(":");
            const call: AppointmentCall = {
              id,
              action: action as Action,
              ifMatch: request.headers.get("If-Match"),
            };
            this.calls.push(call);
            return this.change(call);
          }),
      ),
      http.get(
        /\/api\/coordination\/v1\/appointments\/[^/:]+$/,
        ({ request }) =>
          this.guard(request, () => {
            const appointment = this.get(lastSegment(request));
            return appointment === undefined
              ? problemResponse(404, { title: "Not Found" })
              : HttpResponse.json(appointment, {
                  headers: { ETag: appointment.etag },
                });
          }),
      ),
      http.post("/api/coordination/v1/appointments", async ({ request }) => {
        const body = (await request.json()) as Record<string, unknown>;
        return this.guard(request, () =>
          this.create(body, request.headers.get("Idempotency-Key")),
        );
      }),
      http.get("/api/coordination/v1/appointments", ({ request }) =>
        this.guard(request, () => this.list(new URL(request.url))),
      ),
    ];
  }

  private guard(request: Request, answer: () => Response): Response {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    this.detectMissed();
    return answer();
  }

  /** The scheduled missed-appointment check: a booked appointment past `missedAfter` is missed, and stays booked. */
  private detectMissed(): void {
    const now = Date.now();
    for (const appointment of this.appointments) {
      const after =
        appointment.missedAfter === null
          ? NaN
          : Date.parse(appointment.missedAfter);
      if (appointment.status === "booked" && after <= now) {
        if (appointment.missedAt === null) {
          appointment.missedAt = appointment.missedAfter;
          appointment.missedReason = "notCompleted";
          appointment.etag = nextEtag(appointment.etag);
        }
        appointment.overdue = true;
      }
    }
  }

  private list(url: URL): Response {
    this.listRequests.push(url);
    const query = url.searchParams;
    const caseId = query.get("caseId");
    const statuses = query.getAll("status");
    const types = query.getAll("type");
    const from = query.get("from");
    const to = query.get("to");
    const pageSize = Number(query.get("pageSize") ?? "25");
    const matching = this.appointments
      .filter(
        (appointment) =>
          (caseId === null || appointment.caseId === caseId) &&
          (statuses.length === 0 || statuses.includes(appointment.status)) &&
          (types.length === 0 || types.includes(appointment.type)) &&
          (from === null ||
            Date.parse(appointment.scheduledAt) >= Date.parse(from)) &&
          (to === null || Date.parse(appointment.scheduledAt) < Date.parse(to)),
      )
      .sort(
        (a, b) =>
          Date.parse(a.scheduledAt) - Date.parse(b.scheduledAt) ||
          a.id.localeCompare(b.id),
      );
    const start = Number(query.get("cursor") ?? "0");
    const hasMore = start + pageSize < matching.length;
    return HttpResponse.json<PagedResponseOfAppointmentResponse>({
      items: matching.slice(start, start + pageSize),
      nextCursor: hasMore ? String(start + pageSize) : null,
      hasMore,
    });
  }

  private change(call: AppointmentCall): Response {
    if (call.ifMatch === null || call.ifMatch === "") {
      return problemResponse(428, { title: "Precondition Required" });
    }
    const appointment = this.get(call.id);
    if (appointment === undefined) {
      return problemResponse(404, { title: "Not Found" });
    }
    if (call.ifMatch !== appointment.etag) {
      return problemResponse(412, { title: "Precondition Failed" });
    }
    const target = transitions[call.action][appointment.status];
    if (target === undefined) {
      return problemResponse(409, {
        title: "Conflict",
        detail: `Appointment ${appointment.id} is ${appointment.status}; ${call.action} is not allowed in that status.`,
      });
    }
    const now = Date.now();
    const at = new Date(now).toISOString();
    if (call.action === "book" && Date.parse(appointment.scheduledAt) <= now) {
      return problemResponse(409, {
        title: "Conflict",
        detail:
          "The appointment's start has passed, so it cannot be booked. Propose a new one.",
      });
    }
    const stamps: Record<Action, Partial<AppointmentResponse>> = {
      book: {
        bookedAt: at,
        bookedBy: this.actor,
        missedAfter: new Date(
          Date.parse(appointment.scheduledAt) + missedGraceMinutes * minute,
        ).toISOString(),
      },
      complete: { completedAt: at, completedBy: this.actor },
      cancel: { canceledAt: at, canceledBy: this.actor },
      markNoShow: {
        noShowAt: at,
        noShowBy: this.actor,
        ...(appointment.missedAt === null
          ? { missedAt: at, missedReason: "noShow" as const }
          : {}),
      },
    };
    Object.assign(appointment, stamps[call.action], {
      status: target,
      overdue: false,
      etag: nextEtag(appointment.etag),
    });
    return HttpResponse.json(appointment, {
      headers: { ETag: appointment.etag },
    });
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
      const appointment = this.get(id);
      return replayBody === serialized && appointment !== undefined
        ? HttpResponse.json(appointment, { status: 201 })
        : problemResponse(422, { title: "Unprocessable Content" });
    }
    const errors = validationErrors(body, Date.now());
    if (Object.keys(errors).length > 0) {
      return problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors,
      });
    }
    const appointment: AppointmentResponse = {
      id: `019ae1c0-0000-7000-9000-${String(this.appointments.length + 1).padStart(12, "0")}`,
      caseId: String(body.caseId),
      type: body.type as AppointmentType,
      status: "proposed",
      scheduledAt: new Date(String(body.scheduledAt)).toISOString(),
      durationMinutes: (body.durationMinutes ?? 30) as number,
      location: typeof body.location === "string" ? body.location.trim() : "",
      milestoneId:
        typeof body.milestoneId === "string" ? body.milestoneId : null,
      overdue: false,
      missedAfter: null,
      missedAt: null,
      missedReason: null,
      proposedAt: new Date().toISOString(),
      bookedAt: null,
      bookedBy: null,
      completedAt: null,
      completedBy: null,
      canceledAt: null,
      canceledBy: null,
      noShowAt: null,
      noShowBy: null,
      etag: '"1"',
    };
    this.appointments.push(appointment);
    this.replays.set(
      idempotencyKey,
      JSON.stringify([serialized, appointment.id]),
    );
    return HttpResponse.json(appointment, {
      status: 201,
      headers: { ETag: appointment.etag },
    });
  }
}

function lastSegment(request: Request): string {
  return new URL(request.url).pathname.split("/").at(-1) ?? "";
}

function nextEtag(etag: string): string {
  return `"${String(Number(etag.replaceAll('"', "")) + 1)}"`;
}

/** The default appointment handlers, for every test that does not serve its own fake: no appointments. */
export const appointmentHandlers: HttpHandler[] =
  new AppointmentApiFake().handlers();
