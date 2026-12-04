// Test-only: MSW handlers that behave like the Insights API's dashboard endpoints on the BFF route
// (/api/insights/v1/insights/...), over synthetic data. The rules (the range defaults to the 30 days ending today, both
// days included; `from` after `to` or a range over 366 days is a 400; every day of the range is in the answer, zeros
// included) are written out here from the insights README ("API"), not imported from the screen.
import { http, HttpResponse } from "msw";
import type { HttpHandler } from "msw";
import {
  buildAlertStats,
  buildTaskSla,
  buildWorkload,
  daysBetween,
  emptyDashboard,
} from "@/features/insights/testing/insights-fixtures";
import type {
  AlertActivity,
  SlaActivity,
} from "@/features/insights/testing/insights-fixtures";
import type {
  CoordinatorWorkload,
  DashboardSummary,
} from "@/shared/api/generated/insights";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";

const base = "/api/insights/v1/insights";

export type InsightsEndpoint =
  "dashboard" | "alert-stats" | "task-sla" | "workload";

export interface InsightsData {
  /** The key figures; without it, a fresh database's (every count zero) as of the request. */
  dashboard?: DashboardSummary;
  alerts?: AlertActivity;
  sla?: SlaActivity;
  workload?: CoordinatorWorkload[];
}

const dayMs = 24 * 60 * 60 * 1000;

/** The API's range: `from` and `to` from the query, by default the 30 days ending today (UTC). */
function rangeOf(url: URL): { from: string; to: string } | Response {
  const today = new Date(Date.now()).toISOString().slice(0, 10);
  const to = url.searchParams.get("to") ?? today;
  const from =
    url.searchParams.get("from") ??
    new Date(Date.parse(`${to}T00:00:00Z`) - 29 * dayMs)
      .toISOString()
      .slice(0, 10);
  if (from > to) {
    return problemResponse(400, {
      title: "One or more validation errors occurred.",
      errors: { from: ["from must not be after to."] },
    });
  }
  if (daysBetween(from, to).length > 366) {
    return problemResponse(400, {
      title: "One or more validation errors occurred.",
      errors: { to: ["The range may not be longer than 366 days."] },
    });
  }
  return { from, to };
}

/**
 * A fake of the insights reads for one test (`server.use(...fake.handlers())`): its data can change between reads
 * (`fake.data.dashboard = ...`, as new events would change it), an endpoint can fail with a status
 * (`fake.failures["task-sla"] = 503`), and every request is recorded.
 */
export class InsightsApiFake {
  data: InsightsData;
  readonly requests: URL[] = [];
  failures: Partial<Record<InsightsEndpoint, number>> = {};

  constructor(data: InsightsData = {}) {
    this.data = data;
  }

  /** The requests made to one endpoint, in order. */
  requestsTo(endpoint: InsightsEndpoint): URL[] {
    return this.requests.filter((url) =>
      url.pathname.endsWith(`/insights/${endpoint}`),
    );
  }

  handlers(): HttpHandler[] {
    const read = (endpoint: InsightsEndpoint, answer: (url: URL) => Response) =>
      http.get(`${base}/${endpoint}`, ({ request }) => {
        const rejected = rejectWithoutCsrfHeader(request);
        if (rejected !== undefined) {
          return rejected;
        }
        const url = new URL(request.url);
        this.requests.push(url);
        const failure = this.failures[endpoint];
        if (failure !== undefined) {
          return problemResponse(failure, {
            title: failure >= 500 ? "Service unavailable" : "Error",
          });
        }
        return answer(url);
      });

    return [
      read("dashboard", () =>
        HttpResponse.json(
          this.data.dashboard ??
            emptyDashboard(new Date(Date.now()).toISOString()),
        ),
      ),
      read("alert-stats", (url) => {
        const range = rangeOf(url);
        return range instanceof Response
          ? range
          : HttpResponse.json(
              buildAlertStats(range.from, range.to, this.data.alerts),
            );
      }),
      read("task-sla", (url) => {
        const range = rangeOf(url);
        return range instanceof Response
          ? range
          : HttpResponse.json(
              buildTaskSla(range.from, range.to, this.data.sla),
            );
      }),
      read("workload", () =>
        HttpResponse.json(
          buildWorkload(
            this.data.workload ?? [],
            new Date(Date.now()).toISOString(),
          ),
        ),
      ),
    ];
  }
}

/**
 * The default handlers (src/test/msw/handlers.ts): a fresh database, where insights has consumed no event yet, so the
 * dashboard shows zeros and empty charts, as the guard tests' screens do.
 */
export const insightsHandlers: HttpHandler[] = new InsightsApiFake().handlers();
