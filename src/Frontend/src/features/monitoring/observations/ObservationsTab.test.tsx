import { screen, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { caseId } from "@/features/care-management/testing/case-fixtures";
import {
  maxObservationPages,
  observationPageSize,
} from "@/features/monitoring/api/observations";
import { MonitoringApiFake } from "@/features/monitoring/testing/handlers";
import {
  buildObservation,
  fixtureNow,
  newestFirst,
} from "@/features/monitoring/testing/observation-fixtures";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The Observations tab of a case (/cases/$caseId?tab=observations, #74) through the app's router, against a fake of the
// Monitoring API with its own copy of the catalog and bands (testing/handlers.ts): who sees the tab, the charts with
// their bands, abnormal readings and text alternatives, the table fallback, and the time range in the address.

const observationsPath = `/cases/${caseId(1)}?tab=observations`;

/** A clinician who may read observations but not record them: no ADR-018 persona has that, so it is made here. */
const readOnlyClinician: CurrentUser = {
  ...demoPersonas.drLee,
  permissions: demoPersonas.drLee.permissions.filter(
    (permission) => permission !== "observations.record",
  ),
};

function serve(fake = new MonitoringApiFake()) {
  server.use(...fake.handlers());
  return fake;
}

async function renderTab(
  path = observationsPath,
  user: CurrentUser = demoPersonas.cora,
) {
  const result = renderRoute(path, { user });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "heading",
    { level: 1, name: "PT-900001" },
    { timeout: 5_000 },
  );
  return result;
}

function tabNames() {
  return within(screen.getByRole("tablist", { name: "Case sections" }))
    .getAllByRole("tab")
    .map((tab) => tab.textContent);
}

function chart(name: string) {
  return screen.getByRole("figure", { name });
}

describe("the Observations tab", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it.each([
    ["a coordinator", demoPersonas.cora],
    ["a clinician", demoPersonas.drLee],
  ])("is shown to %s, with observations.read", async (_, user) => {
    serve();
    const { router, user: events } = await renderTab(
      `/cases/${caseId(1)}`,
      user,
    );

    expect(tabNames()).toContain("Observations");

    await events.click(screen.getByRole("tab", { name: "Observations" }));

    expect(router.state.location.search).toEqual({ tab: "observations" });
    expect(
      await screen.findByRole("heading", { level: 2, name: "Vitals" }),
    ).toBeVisible();
    expect(
      await screen.findByRole("figure", { name: "Heart rate (/min)" }),
    ).toBeVisible();
  });

  it("is hidden from an operations manager, and a link to it opens the Overview", async () => {
    const fake = serve();
    let monitoringRequests = 0;
    // The sidebar's alert counter (alerts.read, which Omar has) is not the tab's: only the readings and the catalog count.
    const count = ({ request }: { request: Request }) => {
      const { pathname } = new URL(request.url);
      if (
        pathname.startsWith("/api/monitoring/") &&
        !pathname.startsWith("/api/monitoring/v1/alerts")
      ) {
        monitoringRequests += 1;
      }
    };
    server.events.on("request:start", count);
    try {
      await renderTab(observationsPath, demoPersonas.omar);

      expect(tabNames()).not.toContain("Observations");
      expect(screen.getByRole("tab", { name: "Overview" })).toHaveAttribute(
        "aria-selected",
        "true",
      );
      expect(
        screen.getByRole("region", { name: "Key dates" }),
      ).toBeInTheDocument();
      expect(monitoringRequests).toBe(0);
      expect(fake.listRequests).toEqual([]);
    } finally {
      server.events.removeListener("request:start", count);
    }
  });

  it("draws one chart per type with readings, in the catalog's order, on the type's bands", async () => {
    serve();
    const { container } = await renderTab();

    await screen.findByRole("figure", { name: "Heart rate (/min)" });
    expect(
      screen
        .getAllByRole("figure")
        .map((figure) => within(figure).getByRole("heading").textContent),
    ).toEqual([
      "Heart rate (/min)",
      "Systolic blood pressure (mm[Hg])",
      "Body weight (kg)",
    ]);

    // Systolic: medium above 140, high above 160, critical above 180, each shaded; 148 is medium, 166 high.
    const systolic = chart("Systolic blood pressure (mm[Hg])");
    const bands = systolic.querySelectorAll("[data-band-severity]");
    expect(
      [...bands].map((band) => band.getAttribute("data-band-severity")),
    ).toEqual(["medium", "high", "critical"]);
    expect(within(systolic).getByText("Medium > 140")).toBeInTheDocument();
    expect(marks(systolic)).toEqual({ normal: 5, medium: 1, high: 1 });
    expect(
      within(systolic).getByRole("list", {
        name: "Systolic blood pressure chart key",
      }),
    ).toHaveTextContent(
      "Normal readingMedium: above 140 mm[Hg]High: above 160 mm[Hg]Critical: above 180 mm[Hg]",
    );

    // Heart rate: one band above 120, one below 50; 128 is high.
    const heartRate = chart("Heart rate (/min)");
    expect(marks(heartRate)).toEqual({ normal: 6, high: 1 });
    expect(
      within(heartRate).getByRole("list", { name: /chart key$/ }),
    ).toHaveTextContent("High: above 120 /min or below 50 /min");

    // Weight has no bands: no shading, every reading a plain mark.
    const weight = chart("Body weight (kg)");
    expect(weight.querySelectorAll("[data-band-severity]")).toHaveLength(0);
    expect(marks(weight)).toEqual({ normal: 7 });

    expect(await axe(container)).toHaveNoViolations();
  });

  it("describes each chart in words: the latest reading, the range and the abnormal readings", async () => {
    serve();
    await renderTab();

    const systolic = await screen.findByRole("img", {
      name: "Systolic blood pressure (mm[Hg])",
    });
    expect(systolic).toHaveAccessibleDescription(
      "Latest: 138 mm[Hg] on 3 Dec 2026, 08:00 UTC. 7 readings in the last 7 days, from 124 to 166 mm[Hg]. 2 abnormal: 1 high, 1 medium.",
    );
    expect(
      screen.getByRole("img", { name: "Heart rate (/min)" }),
    ).toHaveAccessibleDescription(
      "Latest: 79 /min on 3 Dec 2026, 08:00 UTC. 7 readings in the last 7 days, from 74 to 128 /min. 1 abnormal: 1 high.",
    );
    expect(
      screen.getByRole("img", { name: "Body weight (kg)" }),
    ).toHaveAccessibleDescription(
      "Latest: 85.7 kg on 3 Dec 2026, 08:00 UTC. 7 readings in the last 7 days, from 82.4 to 85.7 kg. No threshold bands apply; the trend is checked: Weight gain of more than 2 kg in 48 hours or 2.5 kg in 7 days.",
    );
  });

  it("shows a chart's readings as a table, with each grade in words", async () => {
    serve();
    const { user, container } = await renderTab();
    const systolic = await screen.findByRole("figure", {
      name: "Systolic blood pressure (mm[Hg])",
    });
    const toggle = within(systolic).getByRole("button", {
      name: "Show table of Systolic blood pressure readings",
    });
    expect(toggle).toHaveAttribute("aria-expanded", "false");

    await user.click(toggle);

    expect(toggle).toHaveAttribute("aria-expanded", "true");
    expect(toggle).toHaveAccessibleName(
      "Hide table of Systolic blood pressure readings",
    );
    const table = within(systolic).getByRole("table", {
      name: "Systolic blood pressure readings, newest first",
    });
    const rows = within(table).getAllByRole("row");
    expect(rows.map((row) => row.textContent)).toEqual([
      "Taken (UTC)ValueStatusSource",
      "3 Dec 2026, 08:00 UTC138 mm[Hg]NormalDevice",
      "2 Dec 2026, 08:00 UTC166 mm[Hg]HighHigh systolic blood pressureDevice",
      "1 Dec 2026, 08:00 UTC135 mm[Hg]NormalDevice",
      "30 Nov 2026, 08:00 UTC148 mm[Hg]MediumElevated systolic blood pressureDevice",
      "29 Nov 2026, 08:00 UTC128 mm[Hg]NormalDevice",
      "28 Nov 2026, 08:00 UTC131 mm[Hg]NormalDevice",
      "27 Nov 2026, 08:00 UTC124 mm[Hg]NormalDevice",
    ]);
    expect(rows[2]).toHaveAttribute("data-severity", "high");
    expect(await axe(container)).toHaveNoViolations();

    // A type without bands is not graded, rather than normal.
    await user.click(
      screen.getByRole("button", {
        name: "Show table of Body weight readings",
      }),
    );
    const weights = screen.getByRole("table", {
      name: "Body weight readings, newest first",
    });
    expect(within(weights).getAllByRole("row")[1]).toHaveTextContent(
      "3 Dec 2026, 08:00 UTC85.7 kgNot gradedEntered by hand",
    );

    await user.click(toggle);

    expect(within(systolic).queryByRole("table")).not.toBeInTheDocument();
  });

  it("keeps the time range in the address and asks the API for that window", async () => {
    const fake = serve();
    const { router, user } = await renderTab();
    await screen.findByRole("figure", { name: "Heart rate (/min)" });
    const before = router.history.length;
    const range = screen.getByRole("group", { name: "Time range" });
    expect(
      within(range).getByRole("button", { name: "7 days" }),
    ).toHaveAttribute("aria-pressed", "true");
    expect(fake.listRequests.at(-1)?.searchParams.get("effectiveFrom")).toBe(
      "2026-11-26T10:00:00.000Z",
    );

    await user.click(within(range).getByRole("button", { name: "48 hours" }));

    expect(router.state.location.search).toEqual({
      tab: "observations",
      range: "48h",
    });
    expect(router.history.length).toBe(before);
    expect(
      await screen.findByRole("img", { name: "Heart rate (/min)" }),
    ).toHaveAccessibleDescription(/2 readings in the last 48 hours/);
    const last = fake.listRequests.at(-1);
    expect(last?.searchParams.get("effectiveFrom")).toBe(
      "2026-12-01T10:00:00.000Z",
    );
    expect(last?.searchParams.get("pageSize")).toBe("100");

    await user.click(within(range).getByRole("button", { name: "7 days" }));

    expect(router.state.location.search).toEqual({ tab: "observations" });
  });

  it("opens the range of a deep link, and falls back to 7 days for an unknown one", async () => {
    serve();
    await renderTab(`${observationsPath}&range=30d`);

    expect(
      await screen.findByRole("button", { name: "30 days" }),
    ).toHaveAttribute("aria-pressed", "true");
    expect(
      await screen.findByRole("img", { name: "Heart rate (/min)" }),
    ).toHaveAccessibleDescription(/in the last 30 days/);
  });

  it("follows the cursor until the window is complete", async () => {
    const readings = newestFirst(
      Array.from({ length: 150 }, (_, index) =>
        buildObservation("8867-4", 70 + (index % 10), index + 1),
      ),
    );
    const fake = serve(new MonitoringApiFake(readings));
    await renderTab();

    expect(
      await screen.findByRole("img", { name: "Heart rate (/min)" }),
    ).toHaveAccessibleDescription(/150 readings in the last 7 days/);
    expect(
      fake.listRequests.map((url) => url.searchParams.get("cursor")),
    ).toEqual([null, "100"]);
  });

  it("says when the window holds more readings than one load fetches", async () => {
    let page = 0;
    server.use(
      http.get("/api/monitoring/v1/cases/:caseId/observations", () => {
        page += 1;
        return HttpResponse.json({
          items: [buildObservation("8867-4", 72, page)],
          nextCursor: String(page),
          hasMore: true,
        });
      }),
    );
    await renderTab();

    expect(
      await screen.findByText(
        /The charts show the latest 1,000 readings of the last 7 days\./,
      ),
    ).toBeVisible();
    expect(page).toBe(maxObservationPages);
    expect(maxObservationPages * observationPageSize).toBe(1000);
  });

  it("says when the case has no readings in the range", async () => {
    serve(new MonitoringApiFake([]));
    await renderTab();

    expect(
      await screen.findByRole("heading", {
        name: "No readings in the last 7 days",
      }),
    ).toBeVisible();
    expect(screen.queryByRole("figure")).not.toBeInTheDocument();
  });

  it("shows the problem details when the readings cannot be loaded, and tries again", async () => {
    const fake = serve();
    let fail = true;
    server.use(
      http.get("/api/monitoring/v1/cases/:caseId/observations", () => {
        if (fail) {
          fail = false;
          return problemResponse(503, { title: "Service Unavailable" });
        }
        return undefined;
      }),
    );
    const { user } = await renderTab();

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Something went wrong (HTTP 503)");

    await user.click(within(alert).getByRole("button", { name: "Try again" }));

    expect(
      await screen.findByRole("figure", { name: "Heart rate (/min)" }),
    ).toBeVisible();
    expect(fake.listRequests).toHaveLength(1);
  });

  it("shows the charts without the record form to a user without observations.record", async () => {
    serve();
    await renderTab(observationsPath, readOnlyClinician);

    expect(
      await screen.findByRole("figure", { name: "Heart rate (/min)" }),
    ).toBeVisible();
    expect(
      screen.queryByRole("region", { name: "Record a reading" }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("form", { name: "Record a reading" }),
    ).not.toBeInTheDocument();
  });

  it("shows the record form to a user with observations.record", async () => {
    serve();
    await renderTab(observationsPath, demoPersonas.drLee);

    expect(
      await screen.findByRole("form", { name: "Record a reading" }),
    ).toBeVisible();
  });
});

/** The reading marks of a chart, counted by severity (`data-severity` on each mark). */
function marks(figure: HTMLElement): Record<string, number> {
  const counts: Record<string, number> = {};
  for (const mark of figure.querySelectorAll("svg[role=img] [data-severity]")) {
    const severity = mark.getAttribute("data-severity") ?? "";
    counts[severity] = (counts[severity] ?? 0) + 1;
  }
  return counts;
}
