import { randomInt } from "node:crypto";
import { signInFromHome } from "../../support/flows.ts";
import { expect, test } from "../../support/fixtures.ts";
import { CaseDetailPage, CasesPage } from "../../support/pages/cases-page.ts";
import { personas, screen } from "../../support/personas.ts";

/** A synthetic patient reference no other test uses: `PT-1` and nine random digits (the demo seed uses PT-9000xx). */
function uniquePatientRef(): string {
  return `PT-1${randomInt(0, 1_000_000_000).toString().padStart(9, "0")}`;
}

/** The ISO date some days before today, in UTC like the API's clock and the browser's (playwright.config.ts). */
function daysAgo(days: number): string {
  const date = new Date();
  date.setUTCDate(date.getUTCDate() - days);
  return date.toISOString().slice(0, 10);
}

// The first write of a v2 context through the whole system (#66): the SPA's intake form, the BFF's token exchange and
// CSRF check, Care Management opening the case and activating the care plan its diagnosis selects, and the BFF
// rewriting the 201's Location to its own path. It signs in through the form, as every @smoke test must (README.md,
// "Personas"), and creates a case with a reference of its own, so it runs in parallel and in any order.
test(
  "a coordinator opens a case and sees its activated care plan",
  { tag: "@smoke" },
  async ({ page, shell, login, axe }) => {
    const persona = personas.cora;
    const cases = new CasesPage(page, axe);
    const detail = new CaseDetailPage(page, axe);
    const patientRef = uniquePatientRef();

    await signInFromHome(shell, login, persona);
    await shell.openFromNavigation(screen("Cases"));
    await shell.expectScreen(screen("Cases"), persona);
    await cases.expectLoaded();

    await cases.openIntake();
    const created = page.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        new URL(response.url()).pathname === "/api/care-management/v1/cases",
    );
    await cases.submitIntake({
      patientRef: patientRef.toLowerCase(),
      primaryDiagnosis: "I509",
      dischargeDate: daysAgo(1),
    });

    const response = await created;
    expect(response.status()).toBe(201);
    const { id } = (await response.json()) as { id: string };
    expect(response.headers().location).toBe(
      `/api/care-management/v1/cases/${id}`,
    );

    await expect(cases.intake).toBeHidden();
    await detail.expectCase(id, patientRef, {
      templateCode: "heart-failure",
      status: "Active",
    });

    // The case page is an address of its own: a reload loads the case from the API through the BFF.
    await page.reload();
    await detail.expectCase(id, patientRef, {
      templateCode: "heart-failure",
      status: "Active",
    });

    // Back on the list, the new case is there, found by its reference.
    await detail.allCasesLink.click();
    await cases.expectLoaded();
    await cases.searchPatientRef(patientRef);
    await expect(cases.row(patientRef)).toContainText("Active");
    await cases.expectLoaded();
  },
);
