import { screen, within } from "@testing-library/react";
import { http } from "msw";
import { describe, expect, it, vi } from "vitest";
import {
  buildCaseResponse,
  caseId,
} from "@/features/care-management/testing/case-fixtures";
import { caseDetailHandler } from "@/features/care-management/testing/handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { axe, server } from "@/test";
import { renderRoute } from "@/test/router";

// The minimal case page of #66 at /cases/$caseId (#67 builds the full one): a deep link loads the case from the API.

describe("CaseDetailPage", () => {
  it("loads a case from its address and shows its care plan", async () => {
    const onHold = buildCaseResponse({
      id: caseId(7),
      patientRef: "PT-900007",
      primaryDiagnosis: "J44.1",
      status: "onHold",
      dischargeDate: "2026-11-20",
    });
    server.use(caseDetailHandler([onHold]));

    const { container } = renderRoute(`/cases/${caseId(7)}`, {
      user: demoPersonas.drLee,
    });

    expect(
      await screen.findByRole("heading", { level: 1, name: "PT-900007" }),
    ).toBeVisible();
    expect(screen.getByText("On hold")).toBeVisible();
    expect(screen.getByText("J44.1")).toBeVisible();
    expect(screen.getByText("20 Nov 2026")).toBeVisible();
    const plan = screen.getByRole("region", { name: "Care plan" });
    expect(plan).toHaveTextContent("heart-failure, version 1");
    expect(plan).toHaveTextContent("Milestones3");
    // The breadcrumbs: the case list, then the case.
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

  it("says when a case has no care plan", async () => {
    server.use(
      caseDetailHandler([buildCaseResponse({ id: caseId(8), carePlan: null })]),
    );

    renderRoute(`/cases/${caseId(8)}`, { user: demoPersonas.cora });

    expect(
      await screen.findByText("This case has no care plan."),
    ).toBeVisible();
  });

  it("shows the problem details of a case that does not exist", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    server.use(caseDetailHandler([]));

    renderRoute(`/cases/${caseId(404)}`, { user: demoPersonas.cora });

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Not Found");
    expect(alert).toHaveTextContent(`Case ${caseId(404)} does not exist.`);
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
