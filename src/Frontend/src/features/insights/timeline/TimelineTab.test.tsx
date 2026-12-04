import { screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { buildCaseResponse } from "@/features/care-management/testing/case-fixtures";
import { caseDetailHandler } from "@/features/care-management/testing/handlers";
import {
  buildTimeline,
  sampleTimeline,
  timelineCaseId,
  timelineEntry,
  timelineFixtureNow,
} from "@/features/insights/testing/timeline-fixtures";
import { TimelineApiFake } from "@/features/insights/testing/timeline-handlers";
import type { TimelineEntry } from "@/shared/api/generated/insights";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The case page's Timeline tab (#88) through the app's router, against a fake of the insights timeline
// (testing/timeline-handlers.ts): the days and entries, the category filter in the address, the pages, the empty and
// failed states, and who sees the tab.

const casePath = `/cases/${timelineCaseId}`;

function serve(entries: TimelineEntry[] = sampleTimeline) {
  const fake = new TimelineApiFake(structuredClone(entries));
  server.use(
    caseDetailHandler([buildCaseResponse({ id: timelineCaseId })]),
    ...fake.handlers(),
  );
  return fake;
}

async function renderTimeline(
  path = `${casePath}?tab=timeline`,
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

function panel() {
  return screen.getByRole("tabpanel", { name: "Timeline" });
}

function filter(name: string) {
  return within(
    screen.getByRole("group", { name: "Filter by category" }),
  ).getByRole("button", { name });
}

function entries() {
  return [...document.querySelectorAll("[data-timeline-entry]")];
}

describe("the case timeline", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(timelineFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("shows the case's events newest first, grouped by day, with the severity in words", async () => {
    serve();
    const { container } = await renderTimeline();

    const today = await screen.findByRole("region", { name: "Today" });
    const days = within(panel())
      .getAllByRole("heading", { level: 3 })
      .map((heading) => heading.textContent);
    expect(days).toEqual([
      "Today",
      "Yesterday",
      "Wednesday, 2 December 2026",
      "Tuesday, 1 December 2026",
    ]);
    const items = within(today).getAllByRole("listitem");
    expect(items).toHaveLength(4);
    expect(items[0]).toHaveTextContent(
      "08:01 UTC·TaskTask alert-follow-up created, Urgent priority",
    );
    expect(items[2]).toHaveTextContent("AlertSeverity: Critical");
    expect(
      today.querySelector('time[datetime="2026-12-04T08:01:05.120318+00:00"]'),
    ).toHaveTextContent("08:01 UTC");
    expect(
      within(panel()).getByText(/Showing 9 events, all of them/),
    ).toBeVisible();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("filters by category, in the address and in the request", async () => {
    const fake = serve();
    const { router, user } = await renderTimeline();
    await screen.findByRole("region", { name: "Today" });
    expect(filter("All")).toHaveAttribute("aria-pressed", "true");

    await user.click(filter("Alerts"));

    await waitFor(() => {
      expect(entries()).toHaveLength(2);
    });
    expect(router.state.location.search).toEqual({
      tab: "timeline",
      category: "alert",
    });
    expect(filter("Alerts")).toHaveAttribute("aria-pressed", "true");
    expect(fake.requests.at(-1)?.searchParams.getAll("category")).toEqual([
      "alert",
    ]);

    await user.click(filter("Tasks"));

    await waitFor(() => {
      expect(entries()).toHaveLength(3);
    });
    expect(router.state.location.search).toEqual({
      tab: "timeline",
      category: "alert,task",
    });

    await user.click(filter("All"));

    await waitFor(() => {
      expect(entries()).toHaveLength(9);
    });
    expect(router.state.location.search).toEqual({ tab: "timeline" });
  });

  it("opens a deep link with its categories, dropping unknown ones", async () => {
    const fake = serve();
    const { router } = await renderTimeline(
      `${casePath}?tab=timeline&category=billing,case`,
    );

    await waitFor(() => {
      expect(entries()).toHaveLength(1);
    });
    expect(router.state.location.search).toEqual({
      tab: "timeline",
      category: "case",
    });
    expect(filter("Case")).toHaveAttribute("aria-pressed", "true");
    expect(fake.requests.at(-1)?.searchParams.getAll("category")).toEqual([
      "case",
    ]);
  });

  it("loads the next page with Load more, on the cursor", async () => {
    const fake = serve(buildTimeline(30));
    const { user } = await renderTimeline();
    await waitFor(() => {
      expect(entries()).toHaveLength(25);
    });
    expect(
      within(panel()).getByText(/Showing 25 events, more load as you scroll/),
    ).toBeVisible();

    await user.click(screen.getByRole("button", { name: "Load more" }));

    await waitFor(() => {
      expect(entries()).toHaveLength(30);
    });
    expect(fake.requests.at(-1)?.searchParams.get("cursor")).not.toBeNull();
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
  });

  it("loads the next page when the end of the list scrolls into view", async () => {
    const observers: { callback: IntersectionObserverCallback }[] = [];
    vi.stubGlobal(
      "IntersectionObserver",
      class {
        constructor(callback: IntersectionObserverCallback) {
          observers.push({ callback });
        }
        observe() {
          // The test calls the callback itself.
        }
        disconnect() {
          // Nothing to release.
        }
      },
    );
    const fake = serve(buildTimeline(30));
    await renderTimeline();
    await waitFor(() => {
      expect(entries()).toHaveLength(25);
    });

    const observer = observers.at(-1);
    observer?.callback(
      [{ isIntersecting: true } as IntersectionObserverEntry],
      {} as IntersectionObserver,
    );

    await waitFor(() => {
      expect(entries()).toHaveLength(30);
    });
    expect(fake.requests).toHaveLength(2);
  });

  it("says when the case has no events yet", async () => {
    serve([]);
    await renderTimeline();

    expect(
      await screen.findByRole("heading", { level: 3, name: "No events yet" }),
    ).toBeVisible();
  });

  it("offers every category when the chosen ones have no events", async () => {
    serve([
      timelineEntry(1, "task", "task-created", timelineFixtureNow, "Created"),
    ]);
    const { router, user } = await renderTimeline(
      `${casePath}?tab=timeline&category=appointment`,
    );

    expect(
      await screen.findByRole("heading", {
        level: 3,
        name: "No events in these categories",
      }),
    ).toBeVisible();
    await user.click(
      screen.getByRole("button", { name: "Show every category" }),
    );
    await waitFor(() => {
      expect(entries()).toHaveLength(1);
    });
    expect(router.state.location.search).toEqual({ tab: "timeline" });
  });

  it("shows a failed read with Try again, which reads it again", async () => {
    const fake = serve();
    fake.failure = 503;
    const { user } = await renderTimeline();

    const problem = await screen.findByRole("alert");
    expect(problem).toHaveTextContent("HTTP 503");

    fake.failure = undefined;
    await user.click(
      within(problem).getByRole("button", { name: "Try again" }),
    );

    expect(await screen.findByRole("region", { name: "Today" })).toBeVisible();
  });

  it("shows new events after Refresh", async () => {
    const fake = serve(sampleTimeline.slice(1));
    const { user } = await renderTimeline();
    await waitFor(() => {
      expect(entries()).toHaveLength(8);
    });

    fake.entries.set(timelineCaseId, structuredClone(sampleTimeline));
    await user.click(screen.getByRole("button", { name: "Refresh" }));

    await waitFor(() => {
      expect(entries()).toHaveLength(9);
    });
  });

  it("is not listed without insights.read, and its link opens the Overview", async () => {
    serve();
    const withoutInsights: CurrentUser = {
      ...demoPersonas.cora,
      permissions: demoPersonas.cora.permissions.filter(
        (permission) => permission !== "insights.read",
      ),
    };
    await renderTimeline(`${casePath}?tab=timeline`, withoutInsights);

    const tabs = screen.getByRole("tablist", { name: "Case sections" });
    expect(
      within(tabs).queryByRole("tab", { name: "Timeline" }),
    ).not.toBeInTheDocument();
    expect(within(tabs).getByRole("tab", { name: "Overview" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
  });
});
