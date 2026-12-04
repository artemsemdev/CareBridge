import { screen, within } from "@testing-library/react";
import { http } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  buildCaseResponse,
  carePlanSummaryOf,
  caseId,
  fixtureToday,
  mixedCarePlan,
} from "@/features/care-management/testing/case-fixtures";
import { caseDetailHandler } from "@/features/care-management/testing/handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The case page at /cases/$caseId (#67), through the app's router: the header, the tabs and their address, and the
// Overview. The Care plan tab has its own tests (care-plan/CarePlanTab.test.tsx).

/** The tabs a care coordinator sees: every one but Audit, which needs audit.read. */
const tabNames = [
  "Overview",
  "Care plan",
  "Observations",
  "Alerts",
  "Tasks",
  "Appointments",
  "Timeline",
];

async function renderCase(path: string, caseItem = buildCaseResponse()) {
  server.use(caseDetailHandler([caseItem]));
  const result = renderRoute(path, { user: demoPersonas.cora });
  // The first render of a file loads the route's code, which takes longer with coverage on.
  await screen.findByRole(
    "heading",
    { level: 1, name: caseItem.patientRef },
    { timeout: 5_000 },
  );
  return result;
}

function tab(name: string) {
  return within(
    screen.getByRole("tablist", { name: "Case sections" }),
  ).getByRole("tab", { name });
}

describe("CaseDetailPage", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(`${fixtureToday}T10:00:00Z`));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("loads a case from its address: the header, the tabs and the Overview", async () => {
    const onHold = buildCaseResponse({
      id: caseId(7),
      patientRef: "PT-900007",
      primaryDiagnosis: "J44.1",
      status: "onHold",
      dischargeDate: "2026-11-20",
      statusChangedAt: "2026-11-30T08:00:00+00:00",
      holdReason: "Patient travelling until 10 December.",
    });
    const { container } = await renderCase(`/cases/${caseId(7)}`, onHold);

    const header = screen
      .getByRole("heading", { level: 1, name: "PT-900007" })
      .closest("header");
    if (header === null) {
      throw new Error("The case has no header.");
    }
    expect(within(header).getByText("On hold")).toBeVisible();
    expect(within(header).getByText("J44.1")).toBeVisible();
    expect(within(header).getByText("20 Nov 2026")).toBeVisible();
    expect(within(header).getByText("heart-failure")).toBeVisible();

    const tabs = within(
      screen.getByRole("tablist", { name: "Case sections" }),
    ).getAllByRole("tab");
    expect(tabs.map((item) => item.textContent)).toEqual(tabNames);
    expect(tab("Overview")).toHaveAttribute("aria-selected", "true");

    const dates = screen.getByRole("region", { name: "Key dates" });
    expect(dates).toHaveTextContent("Case opened29 Nov 2026");
    expect(dates).toHaveTextContent("On hold since30 Nov 2026");
    expect(dates).toHaveTextContent(
      "Hold reasonPatient travelling until 10 December.",
    );
    const progress = screen.getByRole("region", { name: "Care plan progress" });
    expect(
      within(progress).getByRole("progressbar", { name: "Care plan progress" }),
    ).toHaveAttribute("aria-valuetext", "0 of 3 milestones resolved");
    expect(progress).toHaveTextContent(
      "Follow-up phone call within 48 hours of discharge",
    );

    const breadcrumbs = screen.getByRole("navigation", { name: "Breadcrumb" });
    expect(
      within(breadcrumbs).getByRole("link", { name: "Cases" }),
    ).toHaveAttribute("href", "/cases");
    expect(screen.getByRole("link", { name: "All cases" })).toHaveAttribute(
      "href",
      "/cases",
    );
    expect(await axe(container)).toHaveNoViolations();
  });

  it("puts the open tab in the address, without a new history entry", async () => {
    const { router, user } = await renderCase(`/cases/${caseId(1)}`);
    const before = router.history.length;

    await user.click(tab("Care plan"));

    expect(tab("Care plan")).toHaveAttribute("aria-selected", "true");
    expect(router.state.location.search).toEqual({ tab: "care-plan" });
    expect(router.history.length).toBe(before);
    expect(
      await screen.findByRole("heading", { level: 2, name: "Care plan" }),
    ).toBeVisible();

    await user.click(tab("Overview"));

    expect(router.state.location.search).toEqual({});
    expect(router.state.location.href).toBe(`/cases/${caseId(1)}`);
  });

  it("opens the tab of a deep link", async () => {
    await renderCase(`/cases/${caseId(1)}?tab=tasks`);

    expect(tab("Tasks")).toHaveAttribute("aria-selected", "true");
    expect(
      await screen.findByRole("heading", { level: 2, name: "Open tasks" }),
    ).toBeVisible();
  });

  it("falls back to the Overview for an unknown tab", async () => {
    const { router } = await renderCase(`/cases/${caseId(1)}?tab=billing`);

    expect(tab("Overview")).toHaveAttribute("aria-selected", "true");
    expect(router.state.location.search).toEqual({});
  });

  it("moves between the tabs with the arrow keys, Home and End", async () => {
    const { router, user } = await renderCase(`/cases/${caseId(1)}`);

    await user.click(tab("Overview"));
    await user.keyboard("{ArrowRight}");
    expect(tab("Care plan")).toHaveFocus();
    expect(tab("Care plan")).toHaveAttribute("aria-selected", "true");
    expect(router.state.location.search).toEqual({ tab: "care-plan" });

    await user.keyboard("{End}");
    expect(tab("Timeline")).toHaveFocus();
    expect(
      await screen.findByRole("heading", { level: 2, name: "Timeline" }),
    ).toBeVisible();

    await user.keyboard("{Home}");
    expect(tab("Overview")).toHaveFocus();
    // Tab leaves the tab list for the open panel.
    await user.tab();
    expect(screen.getByRole("tabpanel", { name: "Overview" })).toHaveFocus();
  });

  it("opens the Care plan tab from the Overview", async () => {
    const caseItem = buildCaseResponse({
      carePlan: carePlanSummaryOf(mixedCarePlan),
    });
    const { router, user } = await renderCase(`/cases/${caseId(1)}`, caseItem);

    const progress = screen.getByRole("region", { name: "Care plan progress" });
    expect(progress).toHaveTextContent("3 of 6 milestones resolved");
    // The next open milestone is the overdue one.
    expect(progress).toHaveTextContent(
      "Cardiology or primary care follow-up appointmentOverdue",
    );

    await user.click(
      within(progress).getByRole("button", { name: "Open care plan" }),
    );

    expect(router.state.location.search).toEqual({ tab: "care-plan" });
  });

  it("says when a case has no care plan", async () => {
    const closed = buildCaseResponse({
      id: caseId(8),
      status: "closed",
      carePlan: null,
      outcome: "goalsMet",
      endedAt: "2026-12-02T16:00:00+00:00",
    });
    const { user } = await renderCase(`/cases/${caseId(8)}`, closed);

    expect(screen.getByText("This case has no care plan.")).toBeVisible();
    const dates = screen.getByRole("region", { name: "Key dates" });
    expect(dates).toHaveTextContent("Ended2 Dec 2026");
    expect(dates).toHaveTextContent("OutcomeGoals met");

    await user.click(tab("Care plan"));

    expect(screen.getByRole("heading", { name: "No care plan" })).toBeVisible();
  });

  it("shows the problem details of a case that does not exist", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    server.use(caseDetailHandler([]));

    renderRoute(`/cases/${caseId(404)}`, { user: demoPersonas.cora });

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Not Found");
    expect(alert).toHaveTextContent(`Case ${caseId(404)} does not exist.`);
  });

  it("links the operations manager's Audit tab to the case's records in the audit log", async () => {
    server.use(caseDetailHandler([buildCaseResponse()]));
    const { router, user } = renderRoute(`/cases/${caseId(1)}?tab=audit`, {
      user: demoPersonas.omar,
    });

    const link = await screen.findByRole(
      "link",
      { name: "Open the case's audit trail" },
      { timeout: 5_000 },
    );
    expect(tab("Audit")).toHaveAttribute("aria-selected", "true");
    expect(link).toHaveAttribute("href", `/audit?caseId=${caseId(1)}`);

    await user.click(link);

    expect(
      await screen.findByRole("heading", { level: 1, name: "Audit log" }),
    ).toBeVisible();
    expect(router.state.location.search).toEqual({ caseId: caseId(1) });
  });

  it("is guarded like the case list", async () => {
    server.use(
      http.get("/api/care-management/v1/cases/:id", () => problemResponse(500)),
    );

    renderRoute(`/cases/${caseId(1)}`, { user: demoPersonas.ava });

    expect(
      await screen.findByRole("heading", {
        level: 1,
        name: "You do not have access to this page",
      }),
    ).toBeVisible();
  });
});
