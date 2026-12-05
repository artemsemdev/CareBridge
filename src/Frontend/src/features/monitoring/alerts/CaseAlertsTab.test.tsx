import { screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { caseId } from "@/features/care-management/testing/case-fixtures";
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

// The case page's Alerts tab (#305) through the app's router, against the alert API fake: the case's unresolved
// alerts, the links to triage them in the queue and to the case's resolved alerts, and who sees the tab.

const alertsPath = `/cases/${caseId(1)}?tab=alerts`;

/** A clinician without `alerts.read`: no ADR-018 persona has that, so it is made here. */
const noAlertsClinician: CurrentUser = {
  ...demoPersonas.drLee,
  permissions: demoPersonas.drLee.permissions.filter(
    (permission) => permission !== "alerts.read",
  ),
};

function serve(alerts = new AlertApiFake(sampleAlerts)) {
  server.use(...new MonitoringApiFake().handlers(), ...alerts.handlers());
  return alerts;
}

async function renderCase(path = alertsPath, user = demoPersonas.cora) {
  const result = renderRoute(path, { user });
  await screen.findByRole(
    "heading",
    { level: 1, name: "PT-900001" },
    { timeout: 5_000 },
  );
  return result;
}

function tabList() {
  return within(screen.getByRole("tablist", { name: "Case sections" }));
}

describe("the case's Alerts tab", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(fixtureNow));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("lists the case's unresolved alerts and links to their triage in the queue", async () => {
    const alerts = serve(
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
    const { container } = await renderCase();

    expect(tabList().getByRole("tab", { name: "Alerts" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
    const panel = screen.getByRole("tabpanel", { name: "Alerts" });
    const list = await within(panel).findByRole("list", { name: "Alerts" });
    expect(within(list).getAllByRole("listitem")).toHaveLength(6);
    expect(
      within(panel).queryByText("Another case's alert"),
    ).not.toBeInTheDocument();
    expect(
      within(panel).queryByText("A resolved alert"),
    ).not.toBeInTheDocument();
    expect(
      within(panel).getByRole("link", { name: "View in alert queue" }),
    ).toHaveAttribute("href", `/alerts?caseId=${caseId(1)}`);
    expect(
      within(panel).getByRole("link", { name: "resolved alerts of this case" }),
    ).toHaveAttribute("href", `/alerts?caseId=${caseId(1)}&status=resolved`);
    expect(alerts.listRequests.at(-1)?.searchParams.get("caseId")).toBe(
      caseId(1),
    );
    expect(screen.queryByText(/not built yet/i)).not.toBeInTheDocument();
    expect(await axe(container)).toHaveNoViolations();
  });

  it("opens the case's resolved alerts in the queue", async () => {
    serve();
    const { user, router } = await renderCase();
    const panel = screen.getByRole("tabpanel", { name: "Alerts" });

    await user.click(
      within(panel).getByRole("link", { name: "resolved alerts of this case" }),
    );

    await screen.findByRole("heading", { level: 1, name: "Alerts" });
    expect(router.state.location.search).toEqual({
      caseId: caseId(1),
      status: "resolved",
    });
  });

  it("says when the case has no open alert", async () => {
    serve(new AlertApiFake());
    await renderCase();

    expect(
      await screen.findByText("No open alerts for this case."),
    ).toBeVisible();
  });

  it("is not listed without alerts.read, and its link opens the Overview", async () => {
    const alerts = serve();
    await renderCase(alertsPath, noAlertsClinician);

    expect(tabList().queryByRole("tab", { name: "Alerts" })).toBeNull();
    expect(tabList().getByRole("tab", { name: "Overview" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
    expect(alerts.listRequests).toHaveLength(0);
  });
});
