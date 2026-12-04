import { act, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { InsightsApiFake } from "@/features/insights/testing/insights-handlers";
import type { InsightsData } from "@/features/insights/testing/insights-handlers";
import {
  coraSubject,
  insightsFixtureNow,
  sampleAlertActivity,
  sampleDashboard,
  sampleSlaActivity,
  sampleWorkloadItems,
} from "@/features/insights/testing/insights-fixtures";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { createdLiveConnections } from "@/shared/live/testing/fake-live-connection";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The operations dashboard (/insights, #87) through the app's router, against a fake of the insights reads
// (testing/insights-handlers.ts): the key figures and their links, the range in the address, empty and failed parts,
// and the refresh after a live push. Who lands where is in landing.test.tsx.

const sampleData: InsightsData = {
  dashboard: sampleDashboard,
  alerts: sampleAlertActivity,
  sla: sampleSlaActivity,
  workload: sampleWorkloadItems,
};

function serve(data: InsightsData = sampleData) {
  const fake = new InsightsApiFake(structuredClone(data));
  server.use(...fake.handlers());
  return fake;
}

async function renderDashboard(
  path = "/insights",
  user: CurrentUser = demoPersonas.omar,
) {
  const result = renderRoute(path, { user });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "heading",
    { level: 1, name: "Insights" },
    { timeout: 5_000 },
  );
  return result;
}

function card(name: string): HTMLElement {
  return screen.getByRole("article", { name });
}

/** Waits until every part has loaded: the key figures and the three charts. */
async function loaded() {
  await screen.findByRole("article", { name: "Open alerts" });
  await screen.findByRole("figure", { name: "Alerts per day" });
  await screen.findByRole("figure", { name: "Task SLA compliance" });
  await screen.findByRole("figure", { name: "Workload by coordinator" });
}

describe("the operations dashboard", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(insightsFixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("shows the key figures, the critical alerts first, with the time they were computed", async () => {
    serve();
    const { container } = await renderDashboard();
    await loaded();

    expect(card("Active cases")).toHaveTextContent("7");
    const alerts = card("Open alerts");
    expect(alerts).toHaveTextContent("4");
    expect(alerts).toHaveTextContent("1 critical");
    expect(alerts).toHaveTextContent("1 high, 2 medium, 0 low; 1 escalated.");
    expect(alerts).toHaveAttribute("data-urgent", "true");
    expect(card("Overdue tasks")).toHaveTextContent(
      "Past their due time, of 9 open tasks; 3 unassigned.",
    );
    expect(card("Missed milestones")).toHaveTextContent("1");
    expect(card("Upcoming appointments")).toHaveTextContent("3");
    expect(screen.getByText("Updated").closest("p")).toHaveTextContent(
      "Updated 09:30:00 UTC",
    );
    expect(await axe(container)).toHaveNoViolations();
  });

  it("calls the readmission figure a proxy over synthetic data, not a prediction", async () => {
    serve();
    await renderDashboard();
    await loaded();

    const risk = card("Readmission risk (30-day proxy)");
    expect(risk).toHaveTextContent("2 of 6");
    expect(risk).toHaveTextContent("1 readmitted within 30 days of discharge");
    expect(risk).toHaveTextContent("A proxy, not a prediction");
    expect(risk).toHaveTextContent("The data is synthetic");
  });

  it.each([
    ["View active cases", "/cases", { status: "open,active,onHold" }],
    ["View critical alerts", "/alerts", { severity: "critical" }],
    ["View escalated alerts", "/alerts", { escalated: true }],
    ["View overdue tasks", "/tasks", { view: "overdue" }],
    ["View unassigned tasks", "/tasks", { view: "unassigned" }],
  ])("links %s to its filtered screen", async (name, pathname, search) => {
    serve();
    const { router, user } = await renderDashboard();
    await loaded();

    await user.click(screen.getByRole("link", { name }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(pathname);
    });
    expect(router.state.location.search).toEqual(search);
  });

  it("charts the last 30 days by default, and the range chosen in the address", async () => {
    const fake = serve();
    const { router, user } = await renderDashboard();
    await loaded();

    const last = fake.requestsTo("alert-stats").at(-1);
    expect(last?.searchParams.get("from")).toBe("2026-11-05");
    expect(last?.searchParams.get("to")).toBe("2026-12-04");
    const range = screen.getByRole("group", { name: "Date range" });
    expect(
      within(range).getByRole("button", { name: "30 days" }),
    ).toHaveAttribute("aria-pressed", "true");

    await user.click(within(range).getByRole("button", { name: "7 days" }));

    await waitFor(() => {
      expect(router.state.location.search).toEqual({ range: "7d" });
    });
    await screen.findByRole("heading", {
      level: 2,
      name: "Trends over the last 7 days",
    });
    await waitFor(() => {
      expect(fake.requestsTo("task-sla").at(-1)?.searchParams.get("from")).toBe(
        "2026-11-28",
      );
    });
    expect(
      fake.requestsTo("alert-stats").at(-1)?.searchParams.get("from"),
    ).toBe("2026-11-28");
    expect(
      await screen.findByRole("img", { name: "Alerts per day" }),
    ).toHaveAccessibleDescription(
      /^12 alerts raised in the last 7 days: 2 critical, 4 high, 4 medium, 2 low\./,
    );
  });

  it("drops an unknown range from the address and shows 30 days", async () => {
    serve();
    const { router } = await renderDashboard("/insights?range=1y");

    await waitFor(() => {
      expect(router.state.location.search).toEqual({});
    });
    expect(
      screen.getByRole("heading", {
        level: 2,
        name: "Trends over the last 30 days",
      }),
    ).toBeVisible();
  });

  it("opens 90 days from the address", async () => {
    const fake = serve();
    await renderDashboard("/insights?range=90d");
    await loaded();

    expect(
      fake.requestsTo("alert-stats").at(-1)?.searchParams.get("from"),
    ).toBe("2026-09-06");
  });

  it("describes each chart in words and lists its numbers in a table on request", async () => {
    serve();
    const { user } = await renderDashboard();
    await loaded();

    expect(
      screen.getByRole("img", { name: "Task SLA compliance" }),
    ).toHaveAccessibleDescription(
      "83 % of the 12 tasks completed in the last 30 days met their due time: 10 on time, 2 late. Most late in a day: 2, on 3 Dec 2026.",
    );
    const toggle = screen.getByRole("button", {
      name: "Show table of alerts per day",
    });
    await user.click(toggle);
    const table = screen.getByRole("table", {
      name: "Alerts per day (UTC), newest first",
    });
    // 30 days and the header and total rows.
    expect(within(table).getAllByRole("row")).toHaveLength(32);
    expect(toggle).toHaveAttribute("aria-expanded", "true");

    await user.click(
      screen.getByRole("button", {
        name: "Show table of tasks completed per day",
      }),
    );
    const sla = screen.getByRole("table", {
      name: "Tasks completed per day (UTC), newest first",
    });
    const cells = (row: HTMLElement | undefined) =>
      row === undefined
        ? []
        : within(row)
            .getAllByRole("cell")
            .map((cell) => cell.textContent);
    const [, today, yesterday] = within(sla).getAllByRole("row");
    expect(cells(today)).toEqual(["4 Dec 2026", "2", "0", "2", "100 %"]);
    expect(cells(yesterday)).toEqual(["3 Dec 2026", "3", "2", "5", "60 %"]);
    expect(sla).toHaveTextContent("None completed");
  });

  it("names the signed-in user's own workload You, and the others by user id", async () => {
    serve();
    const { user } = await renderDashboard("/insights", demoPersonas.cora);
    await loaded();

    expect(
      screen.getByRole("img", { name: "Workload by coordinator" }),
    ).toHaveAccessibleDescription(
      "14 open tasks, 4 overdue. 3 assignees; the busiest is User fd58f362…, with 5 open and 2 overdue. 3 unassigned, 1 of them overdue.",
    );
    await user.click(
      screen.getByRole("button", {
        name: "Show table of open tasks per assignee",
      }),
    );
    const rows = within(
      screen.getByRole("table", { name: /^Open tasks per assignee/ }),
    ).getAllByRole("rowheader");
    expect(rows.map((row) => row.textContent)).toEqual([
      "User fd58f362-0000-4000-8000-0000000a0002",
      "You",
      "User 9b906d13-0000-4000-8000-0000000a0003",
      "Unassigned",
    ]);
    expect(coraSubject).toBe(demoPersonas.cora.sub);
  });

  it("shows zeros and says the charts have nothing yet on a fresh database", async () => {
    // The default handlers: insights has consumed no event.
    const { container } = await renderDashboard();
    await loaded();

    expect(card("Open alerts")).toHaveTextContent("None critical");
    expect(card("Open alerts")).not.toHaveAttribute("data-urgent");
    expect(card("Readmission risk (30-day proxy)")).toHaveTextContent(
      "No active case was discharged in the last 30 days",
    );
    expect(
      screen.getByText("No alerts were raised in the last 30 days."),
    ).toBeVisible();
    expect(
      screen.getByText(
        "No tasks were completed in the last 30 days, so there is no compliance rate yet.",
      ),
    ).toBeVisible();
    expect(
      screen.getByText("No open tasks: nobody has work waiting."),
    ).toBeVisible();
    expect(screen.queryByRole("img")).not.toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("shows a failed part's problem with Try again, and the other parts", async () => {
    const fake = serve();
    fake.failures["task-sla"] = 503;
    const { user } = await renderDashboard();

    const problem = await screen.findByRole("alert");
    expect(problem).toHaveTextContent("Something went wrong (HTTP 503)");
    expect(
      await screen.findByRole("figure", { name: "Alerts per day" }),
    ).toBeVisible();
    expect(card("Open alerts")).toBeVisible();

    fake.failures = {};
    await user.click(
      within(problem).getByRole("button", { name: "Try again" }),
    );

    expect(
      await screen.findByRole("figure", { name: "Task SLA compliance" }),
    ).toBeVisible();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("shows the problem in place of the key figures when they fail", async () => {
    const fake = serve();
    fake.failures.dashboard = 500;
    await renderDashboard();

    const problem = await screen.findByRole("alert");
    expect(problem).toHaveTextContent("HTTP 500");
    expect(
      screen.queryByRole("article", { name: "Open alerts" }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText(/^Updated/)).not.toBeInTheDocument();
  });

  it("reads everything again on Refresh", async () => {
    const fake = serve();
    const { user } = await renderDashboard();
    await loaded();
    const before = fake.requests.length;
    fake.data.dashboard = { ...sampleDashboard, activeCases: 8 };

    await user.click(screen.getByRole("button", { name: "Refresh" }));

    await waitFor(() => {
      expect(card("Active cases")).toHaveTextContent("8");
    });
    expect(fake.requests.length).toBe(before + 4);
  });
});

describe("the dashboard's live refresh", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("reads the figures again a moment after an alert push, without a reload", async () => {
    vi.useFakeTimers({
      shouldAdvanceTime: true,
      toFake: ["Date", "setTimeout", "clearTimeout"],
    });
    vi.setSystemTime(new Date(insightsFixtureNow));
    const fake = serve();
    await renderDashboard();
    await loaded();
    const [connection] = createdLiveConnections;
    await act(async () => {
      connection?.connect();
      await Promise.resolve();
    });
    expect(
      screen.getByText("Live: alert and task changes refresh the figures."),
    ).toBeVisible();
    const before = fake.requestsTo("dashboard").length;
    fake.data.dashboard = {
      ...sampleDashboard,
      openAlerts: { ...sampleDashboard.openAlerts, total: 5, high: 2 },
    };

    act(() => {
      connection?.emit("alertChanged", {
        change: "raised",
        alertId: "alert-live",
        caseId: "case-1",
        severity: "high",
      });
    });
    // Insights may not have counted it yet: the figures are read a moment later, not at once.
    expect(fake.requestsTo("dashboard")).toHaveLength(before);
    await act(() => vi.advanceTimersByTimeAsync(2_000));

    await waitFor(() => {
      expect(card("Open alerts")).toHaveTextContent("2 high");
    });
    expect(card("Open alerts")).toHaveTextContent("5");
    expect(fake.requestsTo("dashboard").length).toBeGreaterThan(before);
  });
});
