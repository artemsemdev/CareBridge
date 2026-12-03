// Test-only: MSW handlers that behave like the Monitoring API on the BFF route (/api/monitoring/v1/...), over synthetic
// data. src/test/msw/handlers.ts registers `monitoringHandlers` before the generated handlers, so every test starts
// with them; a test that records readings uses its own `MonitoringApiFake` (`server.use(...fake.handlers())`).
//
// The rules (catalog, units, plausible ranges, decimals, the effective-time window, idempotency) are written out here
// from the monitoring README, not imported from the screen, so the tests check the screen against an independent copy.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import { alertHandlers } from "@/features/monitoring/testing/alert-handlers";
import {
  newestFirst,
  observationCatalog,
  observationId,
  sampleReadings,
} from "@/features/monitoring/testing/observation-fixtures";
import type {
  ObservationResponse,
  ObservationTypeResponse,
  PagedResponseOfObservationResponse,
} from "@/shared/api/generated/monitoring";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

const baseUrl = "/api/monitoring/v1";

/** `GET /v1/observation-types`: the catalog. */
export function observationTypesHandler(
  catalog: readonly ObservationTypeResponse[] = observationCatalog,
): HttpHandler {
  return http.get(`${baseUrl}/observation-types`, ({ request }) => {
    return (
      rejectWithoutCsrfHeader(request) ??
      HttpResponse.json({ items: [...catalog] })
    );
  });
}

/**
 * `GET /v1/cases/{caseId}/observations` over `readings()`: the case's readings, newest first, filtered by `code`
 * (repeatable), `effectiveFrom` (inclusive) and `effectiveBefore` (exclusive), in pages of `pageSize` (1 to 100,
 * default 25) with a cursor (here the index of the next item, as text; the API's is opaque). `onRequest` sees every
 * request URL, to assert the params the screen sent.
 */
export function caseObservationsHandler(
  readings: () => readonly ObservationResponse[] = () => sampleReadings,
  onRequest?: (url: URL) => void,
): HttpHandler {
  return http.get(
    `${baseUrl}/cases/:caseId/observations`,
    ({ request, params }) => {
      const rejected = rejectWithoutCsrfHeader(request);
      if (rejected !== undefined) {
        return rejected;
      }
      const url = new URL(request.url);
      onRequest?.(url);
      const { searchParams } = url;
      const pageSize = Number(searchParams.get("pageSize") ?? "25");
      if (!Number.isInteger(pageSize) || pageSize < 1 || pageSize > 100) {
        return problemResponse(400, {
          title: "One or more validation errors occurred.",
          errors: { pageSize: ["The page size must be from 1 to 100."] },
        });
      }
      const codes = searchParams.getAll("code");
      const from = searchParams.get("effectiveFrom");
      const before = searchParams.get("effectiveBefore");
      const matching = newestFirst(readings()).filter(
        (reading) =>
          reading.caseId === params.caseId &&
          (codes.length === 0 || codes.includes(reading.code)) &&
          (from === null ||
            Date.parse(reading.effectiveAt) >= Date.parse(from)) &&
          (before === null ||
            Date.parse(reading.effectiveAt) < Date.parse(before)),
      );
      const start = Number(searchParams.get("cursor") ?? "0");
      const hasMore = start + pageSize < matching.length;
      return HttpResponse.json<PagedResponseOfObservationResponse>({
        items: matching.slice(start, start + pageSize),
        nextCursor: hasMore ? String(start + pageSize) : null,
        hasMore,
      });
    },
  );
}

/** One `POST /v1/observations` the fake received: the body and the `Idempotency-Key`. */
export interface RecordObservationCall {
  body: Record<string, unknown>;
  idempotencyKey: string | null;
}

/** When the fake records a reading. */
const recordedAt = "2026-12-03T10:00:01.000000+00:00";

const day = 24 * 60 * 60 * 1000;

/** The `400` field errors of a reading, by the rules of the monitoring README ("The rules of a reading"). */
function validationErrors(
  body: Record<string, unknown>,
  catalog: readonly ObservationTypeResponse[],
): Record<string, string[]> {
  const errors: Record<string, string[]> = {};
  const type = catalog.find((candidate) => candidate.code === body.code);
  if (typeof body.caseId !== "string" || body.caseId === "") {
    errors.caseId = ["A case id is required."];
  }
  if (type === undefined) {
    errors.code = [`${String(body.code)} is not a known observation code.`];
  } else if (body.unit !== type.unit) {
    errors.unit = [
      `${type.display} is recorded in ${type.unit} (UCUM, case-sensitive); convert the value first.`,
    ];
  }
  const value = body.value;
  if (typeof value !== "number") {
    errors.value = ["A value is required."];
  } else if (
    type !== undefined &&
    (value < Number(type.plausibleRange.minimum) ||
      value > Number(type.plausibleRange.maximum))
  ) {
    errors.value = [
      `The value is not a plausible ${type.display}: it must be from ${String(type.plausibleRange.minimum)} to ${String(type.plausibleRange.maximum)} ${type.unit}.`,
    ];
  } else if (!/^-?\d+(\.\d{1,2})?$/.test(String(value))) {
    errors.value = ["A value has at most 2 decimal places."];
  }
  const effectiveAt =
    typeof body.effectiveAt === "string" ? Date.parse(body.effectiveAt) : NaN;
  if (Number.isNaN(effectiveAt)) {
    errors.effectiveAt = ["An effective time is required."];
  } else if (effectiveAt > Date.now() + 5 * 60 * 1000) {
    errors.effectiveAt = [
      "The effective time cannot be in the future (a device clock may be at most 5 minutes ahead).",
    ];
  } else if (effectiveAt < Date.now() - 365 * day) {
    errors.effectiveAt = [
      "The effective time cannot be more than 365 days ago.",
    ];
  }
  if (body.source !== "manual" && body.source !== "device") {
    errors.source = ["The source is manual or device."];
  }
  return errors;
}

/**
 * A stateful fake of the Monitoring API for one test: the catalog, the readings of every case (newest first, filtered
 * and paged as `caseObservationsHandler` does), and recording a reading as the API does it: `Idempotency-Key`
 * required (`400` without it), a repeat with the same key and body replays the first answer, the same key with another
 * body is a `422`, and a reading that breaks a rule is a `400` with the field in `errors`. A recorded reading joins the
 * readings, so the next `GET` returns it. `recordCalls` collects every `POST`; `respondToRecord` may answer one
 * instead (an error, for example).
 */
export class MonitoringApiFake {
  readings: ObservationResponse[];
  readonly catalog: readonly ObservationTypeResponse[];
  readonly recordCalls: RecordObservationCall[] = [];
  readonly listRequests: URL[] = [];
  respondToRecord:
    ((call: RecordObservationCall) => Response | undefined) | undefined;
  private readonly replays = new Map<
    string,
    { body: string; observation: ObservationResponse }
  >();

  constructor(
    readings: readonly ObservationResponse[] = sampleReadings,
    catalog: readonly ObservationTypeResponse[] = observationCatalog,
  ) {
    this.readings = [...readings];
    this.catalog = catalog;
  }

  handlers(): HttpHandler[] {
    return [
      observationTypesHandler(this.catalog),
      caseObservationsHandler(
        () => this.readings,
        (url) => {
          this.listRequests.push(url);
        },
      ),
      http.post(`${baseUrl}/observations`, async ({ request }) => {
        const rejected = rejectWithoutCsrfHeader(request);
        if (rejected !== undefined) {
          return rejected;
        }
        const call: RecordObservationCall = {
          body: (await request.json()) as Record<string, unknown>,
          idempotencyKey: request.headers.get("Idempotency-Key"),
        };
        this.recordCalls.push(call);
        return this.respondToRecord?.(call) ?? this.record(call);
      }),
    ];
  }

  private record({ body, idempotencyKey }: RecordObservationCall): Response {
    if (idempotencyKey === null || idempotencyKey === "") {
      return problemResponse(400, {
        title: "Idempotency-Key required",
        detail: "Send an Idempotency-Key header with every POST.",
      });
    }
    const serialized = JSON.stringify(body);
    const replay = this.replays.get(idempotencyKey);
    if (replay !== undefined) {
      return replay.body === serialized
        ? HttpResponse.json(replay.observation, { status: 201 })
        : problemResponse(422, {
            title: "Unprocessable Content",
            detail:
              "The Idempotency-Key was used with a different request body.",
          });
    }
    const errors = validationErrors(body, this.catalog);
    if (Object.keys(errors).length > 0) {
      return problemResponse(400, {
        title: "One or more validation errors occurred.",
        errors,
      });
    }
    const type = this.catalog.find((candidate) => candidate.code === body.code);
    const observation: ObservationResponse = {
      id: observationId(9000 + this.readings.length),
      caseId: String(body.caseId),
      code: String(body.code),
      display: type?.display ?? "",
      value: body.value as number,
      unit: String(body.unit),
      effectiveAt: new Date(String(body.effectiveAt)).toISOString(),
      source: body.source as ObservationResponse["source"],
      recordedAt,
    };
    this.readings.push(observation);
    this.replays.set(idempotencyKey, { body: serialized, observation });
    return HttpResponse.json(observation, {
      status: 201,
      headers: { Location: `${baseUrl}/observations/${observation.id}` },
    });
  }
}

/**
 * The feature's default handlers: the catalog and the sample readings of case 1 (`fixtureCaseId`), nothing records;
 * and no alerts, with the counters at zero (`alert-handlers.ts`).
 */
export const monitoringHandlers: HttpHandler[] = [
  observationTypesHandler(),
  caseObservationsHandler(),
  ...alertHandlers,
];
