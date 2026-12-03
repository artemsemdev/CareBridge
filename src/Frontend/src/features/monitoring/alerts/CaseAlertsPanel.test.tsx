import { act, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { caseId } from "@/features/care-management/testing/case-fixtures";
import {
  caseAlertsPollInterval,
  caseAlertsPollWindow,
} from "@/features/monitoring/alerts/CaseAlertsPanel";
import {
  buildAlert,
  sampleAlerts,
} from "@/features/monitoring/testing/alert-fixtures";
import { AlertApiFake } from "@/features/monitoring/testing/alert-handlers";
import { MonitoringApiFake } from "@/features/monitoring/testing/handlers";
import { fixtureNow } from "@/features/monitoring/testing/observation-fixtures";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The case's alerts on its Observations tab (#74, #75) through the app's router, against the alert API fake: the
// unresolved alerts of the case, the link to the queue, who sees the panel, and an alert that the rules raise after a
// reading is recorded showing without a reload.

const observationsPath = `/cases/${caseId(1)}?tab=observations`;

/** A clinician without `alerts.read`: no ADR-018 persona has that, so it is made here. */
const noAlertsClinician: CurrentUser = {
  ...demoPersonas.drLee,
  permissions: demoPersonas.drLee.permissions.filter(
    (permission) => permission !== "alerts.read",
  ),
};

function serve(alerts = new AlertApiFake(sampleAlerts)) {
  const monitoring = new MonitoringApiFake();
  server.use(...monitoring.handlers(), ...alerts.handlers());
  return { alerts, monitoring };
}

async function renderTab(user: CurrentUser = demoPersonas.cora) {
  const result = renderRoute(observationsPath, { user });
  await screen.findByRole(
    "heading",
    { level: 1, name: "PT-900001" },
    { timeout: 5_000 },
  );
  return result;
}

function panel() {
  return screen.findByRole("region", { name: "Alerts" });
}

function defined<T>(value: T | undefined): T {
  if (value === undefined) {
    throw new Error("Expected a value.");
  }
  return value;
}

function caseListRequests(fake: AlertApiFake) {
  return fake.listRequests.filter(
    (url) => url.searchParams.get("caseId") === caseId(1),
  ).length;
}

describe("the case's alerts panel", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("lists the case's open and acknowledged alerts, most severe first, and links to the queue", async () => {
    const { alerts } = serve(
      new AlertApiFake([
        ...sampleAlerts,
        buildAlert(7, { caseId: caseId(2), title: "Another case's alert" }),
        buildAlert(8, {
          status: "resolved",
          title: "A resolved alert",
          escalationDueAt: null,
        }),
      ]),
    );
    await renderTab();
    const region = await panel();

    const list = await within(region).findByRole("list", { name: "Alerts" });
    expect(list).toHaveAttribute("aria-live", "polite");
    expect(list).toHaveAttribute("aria-relevant", "additions");
    const items = within(list).getAllByRole("listitem");
    expect(items.map((item) => item.dataset.severity)).toEqual([
      "critical",
      "critical",
      "high",
      "high",
      "medium",
      "low",
    ]);
    expect(within(defined(items[0])).getByText("Escalated")).toBeVisible();
    expect(within(defined(items[1])).getByRole("timer")).toHaveTextContent(
      "Escalates in 9 min",
    );
    expect(within(defined(items[3])).getByText("Acknowledged")).toBeVisible();
    expect(
      within(region).queryByText("Another case's alert"),
    ).not.toBeInTheDocument();
    expect(
      within(region).queryByText("A resolved alert"),
    ).not.toBeInTheDocument();
    expect(
      within(region).getByRole("link", { name: "View in alert queue" }),
    ).toHaveAttribute("href", `/alerts?caseId=${caseId(1)}`);
    const query = alerts.listRequests.at(-1)?.searchParams;
    expect(query?.getAll("status")).toEqual(["open", "acknowledged"]);
    expect(query?.get("caseId")).toBe(caseId(1));
  });

  it("opens the queue filtered to the case", async () => {
    serve();
    const { user, router } = await renderTab();

    await user.click(
      within(await panel()).getByRole("link", { name: "View in alert queue" }),
    );

    await screen.findByRole("heading", { level: 1, name: "Alerts" });
    expect(router.state.location.search).toEqual({ caseId: caseId(1) });
    expect(
      await screen.findByRole("button", {
        name: "One case only: show every case",
      }),
    ).toBeVisible();
  });

  it("says when the case has no open alert", async () => {
    serve(new AlertApiFake());
    await renderTab();

    expect(
      await within(await panel()).findByText("No open alerts for this case."),
    ).toBeVisible();
  });

  it("is not shown without alerts.read", async () => {
    const { alerts } = serve();
    await renderTab(noAlertsClinician);

    await screen.findByRole("figure", { name: "Heart rate (/min)" });
    expect(
      screen.queryByRole("region", { name: "Alerts" }),
    ).not.toBeInTheDocument();
    expect(alerts.listRequests).toHaveLength(0);
  });

  it("has no axe violations", async () => {
    serve();
    await renderTab();
    const region = await panel();
    await within(region).findByRole("list", { name: "Alerts" });

    expect(await axe(region)).toHaveNoViolations();
  });
});

describe("an alert raised by a new reading", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date", "setInterval", "clearInterval"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("shows without a reload: the panel polls every 2 seconds for 30 seconds after the reading", async () => {
    const { alerts, monitoring } = serve(new AlertApiFake());
    const { user } = await renderTab();
    const region = await panel();
    await within(region).findByText("No open alerts for this case.");

    const form = screen.getByRole("form", { name: "Record a reading" });
    await user.selectOptions(
      within(form).getByLabelText("Measurement"),
      "Heart rate",
    );
    await user.type(within(form).getByLabelText("Value"), "135");
    await user.click(
      within(form).getByRole("button", { name: "Record reading" }),
    );
    await waitFor(() => {
      expect(monitoring.readings.some((reading) => reading.value === 135)).toBe(
        true,
      );
    });

    // The rules raise the alert a moment later, after the reading's request has returned.
    const afterRecording = caseListRequests(alerts);
    alerts.raise(
      buildAlert(9, {
        severity: "high",
        raisedMinutesAgo: 0,
        title: "High heart rate",
        description: "Heart rate 135 /min is above 130.",
      }),
    );
    await act(() => vi.advanceTimersByTimeAsync(caseAlertsPollInterval));

    const item = await within(region).findByRole("listitem");
    expect(item).toHaveTextContent("High heart rate");
    expect(caseListRequests(alerts)).toBeGreaterThan(afterRecording);

    // It keeps looking for a while, then goes back to every 30 seconds.
    await act(() => vi.advanceTimersByTimeAsync(caseAlertsPollWindow));
    const settled = caseListRequests(alerts);
    await act(() => vi.advanceTimersByTimeAsync(20_000));
    expect(caseListRequests(alerts) - settled).toBeLessThanOrEqual(1);
  });

  it("refreshes the sidebar's counter too", async () => {
    const { alerts } = serve(new AlertApiFake());
    const { user } = await renderTab();
    await within(await panel()).findByText("No open alerts for this case.");
    const summaries = alerts.summaryRequests;

    const form = screen.getByRole("form", { name: "Record a reading" });
    await user.selectOptions(
      within(form).getByLabelText("Measurement"),
      "Heart rate",
    );
    await user.type(within(form).getByLabelText("Value"), "135");
    await user.click(
      within(form).getByRole("button", { name: "Record reading" }),
    );

    await waitFor(() => {
      expect(alerts.summaryRequests).toBeGreaterThan(summaries);
    });
  });
});
