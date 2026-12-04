import { act, screen, within } from "@testing-library/react";
import { http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  alertId,
  buildAlert,
  manyAlerts,
  minutesAgo,
  sampleAlerts,
} from "@/features/monitoring/testing/alert-fixtures";
import { AlertApiFake } from "@/features/monitoring/testing/alert-handlers";
import {
  fixtureCaseId,
  fixtureNow,
} from "@/features/monitoring/testing/observation-fixtures";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The alert queue (/alerts, #75) through the app's router, against a fake of the alert API with its own copy of the
// state machine, triage order and filters (testing/alert-handlers.ts): the order, the filters in the address, paging,
// who sees what, and the SLA countdown. Triage and the keyboard are in AlertTriage.test.tsx.

function serve(fake = new AlertApiFake(sampleAlerts)) {
  server.use(...fake.handlers());
  return fake;
}

async function renderQueue(
  path = "/alerts",
  user: CurrentUser = demoPersonas.cora,
) {
  const result = renderRoute(path, { user });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "heading",
    { level: 1, name: "Alerts" },
    { timeout: 5_000 },
  );
  return result;
}

/** The queue's rows, after it loaded. */
async function rows() {
  const table = await screen.findByRole("table", {
    name: /^Alerts, most severe first/,
  });
  return within(table).getAllByRole("row").slice(1);
}

/** The alert titles in the queue's order, read from each row's case link ("View case: {title}"). */
async function titles() {
  return (await rows()).map((tableRow) =>
    within(tableRow)
      .getByRole("link", { name: /^View case/ })
      .getAttribute("aria-label")
      ?.replace(/^View case: /, ""),
  );
}

/** The row of one alert. */
function row(id: string): HTMLElement {
  return defined(
    document.querySelector<HTMLElement>(`tr[data-alert-id="${id}"]`) ??
      undefined,
  );
}

function defined<T>(value: T | undefined): T {
  if (value === undefined) {
    throw new Error("Expected a value.");
  }
  return value;
}

function pressed(group: string) {
  return within(screen.getByRole("group", { name: group }))
    .getAllByRole("button", { pressed: true })
    .map((button) => button.textContent);
}

describe("the alert queue", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("shows the open and acknowledged alerts in the API's triage order", async () => {
    const fake = serve(
      new AlertApiFake([
        ...sampleAlerts,
        buildAlert(7, {
          status: "resolved",
          title: "Resolved alert",
          escalationDueAt: null,
        }),
      ]),
    );
    await renderQueue();

    expect(await titles()).toEqual([
      "Critical oxygen saturation",
      "Critical oxygen saturation",
      "High systolic blood pressure",
      "High heart rate",
      "Weight gain of more than 2 kg in 48 hours",
      "Missed milestone: follow-up call",
    ]);
    expect(fake.listRequests[0]?.searchParams.getAll("status")).toEqual([
      "open",
      "acknowledged",
    ]);
    expect(pressed("Filter by status")).toEqual(["Open", "Acknowledged"]);
    expect(pressed("Filter by severity")).toEqual(["All severities"]);
  });

  it("shows each alert's severity, status, escalation and case", async () => {
    serve();
    await renderQueue();
    await rows();

    expect(within(row(alertId(1))).getByText("Critical")).toBeVisible();
    expect(within(row(alertId(1))).getByText("Escalated")).toBeVisible();
    expect(within(row(alertId(2))).getByRole("timer")).toHaveTextContent(
      "Escalates in 9 min",
    );
    expect(within(row(alertId(4))).getByText("Acknowledged")).toBeVisible();
    expect(
      within(row(alertId(5))).getByText("Trend · repeated 2 times"),
    ).toBeVisible();
    expect(
      within(row(alertId(5))).getByRole("link", {
        name: "View case: Weight gain of more than 2 kg in 48 hours",
      }),
    ).toHaveAttribute("href", `/cases/${fixtureCaseId}?tab=observations`);
    expect(
      within(row(alertId(6))).getByRole("link", { name: /^View case/ }),
    ).toHaveAttribute("href", `/cases/${fixtureCaseId}?tab=care-plan`);
  });

  it("reads its filters from the address and sends them to the API", async () => {
    const fake = serve();
    await renderQueue(
      `/alerts?severity=critical&escalated=true&caseId=${fixtureCaseId}`,
    );

    expect(await titles()).toEqual(["Critical oxygen saturation"]);
    const query = fake.listRequests.at(-1)?.searchParams;
    expect(query?.getAll("severity")).toEqual(["critical"]);
    expect(query?.get("escalated")).toBe("true");
    expect(query?.get("caseId")).toBe(fixtureCaseId);
    expect(pressed("Filter by severity")).toEqual(["Critical"]);
    expect(screen.getByLabelText("Escalation")).toHaveValue("true");
    expect(
      screen.getByRole("button", { name: "One case only: show every case" }),
    ).toBeVisible();
  });

  it("writes the filters into the address as they change", async () => {
    serve();
    const { router, user } = await renderQueue();
    await rows();

    await user.click(screen.getByRole("button", { name: "High" }));
    await user.click(screen.getByRole("button", { name: "Critical" }));
    await user.click(screen.getByRole("button", { name: "Resolved" }));
    await user.selectOptions(screen.getByLabelText("Escalation"), "false");

    expect(router.state.location.search).toEqual({
      severity: "critical,high",
      status: "open,acknowledged,resolved",
      escalated: false,
    });
    expect(await titles()).toEqual([
      "Critical oxygen saturation",
      "High systolic blood pressure",
      "High heart rate",
    ]);

    await user.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(router.state.location.search).toEqual({});
    expect(await rows()).toHaveLength(6);
  });

  it("corrects an invalid address to the default view", async () => {
    serve();
    const { router } = await renderQueue(
      "/alerts?severity=urgent&caseId=PT-1&escalated=maybe",
    );
    await rows();

    expect(router.state.location.search).toEqual({});
  });

  it("says when no alert matches the filters, and clears them", async () => {
    serve();
    const { user, router } = await renderQueue(
      "/alerts?type=trend&severity=low",
    );

    expect(
      await screen.findByRole("heading", {
        name: "No alerts match these filters",
      }),
    ).toBeVisible();
    // The empty state's button; the filters have one too.
    const [, clear] = screen.getAllByRole("button", { name: "Clear filters" });
    await user.click(defined(clear));
    expect(router.state.location.search).toEqual({});
  });

  it("says when nothing needs triage", async () => {
    serve(new AlertApiFake());
    await renderQueue();

    expect(
      await screen.findByRole("heading", { name: "No alerts to triage" }),
    ).toBeVisible();
  });

  it("loads the next page of the cursor with Load more", async () => {
    const fake = serve(new AlertApiFake(manyAlerts(30)));
    const { user } = await renderQueue();

    expect(await rows()).toHaveLength(25);
    expect(screen.getByText("Showing the first 25 alerts.")).toBeVisible();
    await user.click(screen.getByRole("button", { name: "Load more" }));

    await screen.findByText("Showing all 30 alerts.");
    expect(await rows()).toHaveLength(30);
    expect(fake.listRequests.at(-1)?.searchParams.get("cursor")).toBe("25");
    expect(
      screen.queryByRole("button", { name: "Load more" }),
    ).not.toBeInTheDocument();
  });

  it("shows the API's problem and tries again", async () => {
    serve();
    let fail = true;
    // Answers before the fake while `fail` is set; then the fake answers.
    server.use(
      http.get("/api/monitoring/v1/alerts", () =>
        fail
          ? problemResponse(503, { title: "Service Unavailable" })
          : undefined,
      ),
    );
    const { user } = await renderQueue();

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Something went wrong",
    );
    fail = false;
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await rows()).toHaveLength(6);
  });

  it("offers no triage to the operations manager, who may only read", async () => {
    serve();
    await renderQueue("/alerts", demoPersonas.omar);

    expect(await rows()).toHaveLength(6);
    expect(screen.queryByRole("checkbox")).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /^Acknowledge:/ }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /^Resolve:/ }),
    ).not.toBeInTheDocument();
  });

  it("is not open to the auditor", async () => {
    const fake = serve();
    renderRoute("/alerts", { user: demoPersonas.ava });

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "You do not have access to this page",
      }),
    ).toBeVisible();
    expect(fake.listRequests).toHaveLength(0);
  });

  it("has no axe violations", async () => {
    serve();
    const { container } = await renderQueue();
    await rows();

    expect(await axe(container)).toHaveNoViolations();
  });
});

describe("the SLA countdown", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date", "setInterval", "clearInterval"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("counts down without announcing, then announces the escalation once", async () => {
    const fake = serve(
      new AlertApiFake([
        buildAlert(1, {
          severity: "critical",
          raisedMinutesAgo: 13,
          // Due between two polls of the queue (every 30 seconds), so the countdown, not a poll, sees it first.
          escalationDueAt: minutesAgo(-1.75),
        }),
        buildAlert(2, { severity: "high" }),
      ]),
    );
    await renderQueue();
    await rows();
    const timer = within(row(alertId(1))).getByRole("timer");
    const announcer = () =>
      screen
        .getAllByRole("status")
        .find((status) => status.classList.contains("sr-only"));

    expect(timer).toHaveAttribute("aria-live", "off");
    expect(timer).toHaveTextContent("Escalates in 2 min");
    await act(() => vi.advanceTimersByTimeAsync(61_000));
    expect(timer).toHaveTextContent("Escalates in 44 s");
    expect(announcer()).toHaveTextContent("");

    await act(() => vi.advanceTimersByTimeAsync(60_000));

    expect(announcer()).toHaveTextContent(
      "Escalation due: Critical oxygen saturation. Nobody acknowledged this critical alert in time.",
    );
    // The queue is read again, and the API has escalated the alert by then.
    await rows();
    expect(await within(row(alertId(1))).findByText("Escalated")).toBeVisible();
    expect(fake.get(alertId(1))?.escalatedAt).not.toBeNull();
    expect(
      within(row(alertId(1))).queryByRole("timer"),
    ).not.toBeInTheDocument();
  });
});
