// Test-only: an MSW fake of the case timeline (`GET /api/insights/v1/insights/cases/{caseId}/timeline`, #86) over
// synthetic entries. Its rules are written out from the insights README ("API"), not imported from the screen: newest
// first, `category` repeated and matching any of its values, `pageSize` 1 to 100 (default 25), an opaque cursor tied to
// its case (another case's, or a malformed one, is a 400 on `cursor`), and an empty timeline for a case without events.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import type {
  PagedResponseOfTimelineEntry,
  TimelineEntry,
} from "@/shared/api/generated/insights";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

const knownCategories = [
  "case",
  "carePlan",
  "observation",
  "alert",
  "task",
  "appointment",
  "notification",
];

function validation(field: string, message: string): Response {
  return problemResponse(400, {
    title: "One or more validation errors occurred.",
    errors: { [field]: [message] },
  });
}

function newestFirst(a: TimelineEntry, b: TimelineEntry): number {
  return (
    Date.parse(b.occurredAt) - Date.parse(a.occurredAt) ||
    b.eventId.localeCompare(a.eventId)
  );
}

/**
 * A fake of the timeline for one test (`server.use(...fake.handlers())`): the entries of each case can change between
 * reads (`fake.entries.set(caseId, [...])`, as insights consumes new events), the endpoint can fail with a status
 * (`fake.failure = 503`), and every request is recorded.
 */
export class TimelineApiFake {
  readonly entries: Map<string, TimelineEntry[]>;
  readonly requests: URL[] = [];
  failure: number | undefined;

  constructor(entries: TimelineEntry[] = []) {
    this.entries = new Map();
    for (const entry of entries) {
      this.entries.set(entry.caseId, [
        ...(this.entries.get(entry.caseId) ?? []),
        entry,
      ]);
    }
  }

  private page(caseId: string, url: URL): Response {
    const categories = url.searchParams.getAll("category");
    const unknown = categories.find(
      (value) => !knownCategories.includes(value),
    );
    if (unknown !== undefined) {
      return validation(
        "category",
        `The category must be one of: ${knownCategories.join(", ")}.`,
      );
    }
    const pageSize = Number(url.searchParams.get("pageSize") ?? "25");
    if (!Number.isInteger(pageSize) || pageSize < 1 || pageSize > 100) {
      return validation("pageSize", "The pageSize must be from 1 to 100.");
    }
    const cursor = url.searchParams.get("cursor");
    let offset = 0;
    if (cursor !== null) {
      let decoded = "";
      try {
        decoded = atob(cursor);
      } catch {
        // Malformed: rejected below.
      }
      const [cursorCase, cursorOffset] = decoded.split("|");
      offset = Number(cursorOffset);
      if (cursorCase !== caseId || !Number.isInteger(offset) || offset < 0) {
        return validation("cursor", "The cursor is not valid for this case.");
      }
    }
    const matching = (this.entries.get(caseId) ?? [])
      .filter(
        (entry) =>
          categories.length === 0 || categories.includes(entry.category),
      )
      .sort(newestFirst);
    const items = matching.slice(offset, offset + pageSize);
    const hasMore = offset + pageSize < matching.length;
    return HttpResponse.json({
      items,
      nextCursor: hasMore
        ? btoa(`${caseId}|${String(offset + pageSize)}`)
        : null,
      hasMore,
    } satisfies PagedResponseOfTimelineEntry);
  }

  handlers(): HttpHandler[] {
    return [
      http.get(
        "/api/insights/v1/insights/cases/:caseId/timeline",
        ({ request, params }) => {
          const rejected = rejectWithoutCsrfHeader(request);
          if (rejected !== undefined) {
            return rejected;
          }
          const url = new URL(request.url);
          this.requests.push(url);
          if (this.failure !== undefined) {
            return problemResponse(this.failure, {
              title: this.failure >= 500 ? "Service unavailable" : "Error",
            });
          }
          return this.page(String(params.caseId), url);
        },
      ),
    ];
  }
}

/** The default handlers (src/test/msw/handlers.ts): insights has consumed no event yet, so every timeline is empty. */
export const timelineHandlers: HttpHandler[] = new TimelineApiFake().handlers();
