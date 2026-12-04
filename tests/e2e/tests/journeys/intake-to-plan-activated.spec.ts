import { daysAgo, uniquePatientRef } from "../../support/care-management.ts";
import { signInFromHome } from "../../support/flows.ts";
import { expect, test } from "../../support/fixtures.ts";
import { CaseDetailPage, CasesPage } from "../../support/pages/cases-page.ts";
import { TimelineTab } from "../../support/pages/timeline-tab.ts";
import { personas, screen } from "../../support/personas.ts";

// Journey 1 of #90: intake → care plan activated. Cora, the care coordinator, signs in, takes a patient in through the
// intake form, and the case opens Active with the care plan its diagnosis selects: the BFF's token exchange and CSRF
// check, Care Management opening the case and activating the plan in one transaction, the BFF rewriting the 201's
// Location to its own path, and Insights projecting both events onto the case's timeline. The plan is not built by
// hand: intake selects the template by the diagnosis (CareManagement README, "Selection") and activates it.
//
// @smoke, the pull request's guard of the first write through the whole system, so it signs in through the form (the
// smoke run skips the setup project) and creates its case with a reference of its own.

/** The COPD template's milestones (CareManagement.Domain/Templates/copd.v1.json), each due after the discharge. */
const copdMilestones = [
  "Follow-up phone call within 48 hours of discharge",
  "Inhaler technique education with teach-back",
  "Reconcile discharge medications, including inhalers and any steroid course",
  "Pulmonology or primary care follow-up appointment",
  "Pulmonary rehabilitation referral confirmed",
  "30-day post-discharge review",
] as const;

test(
  "journey 1: Cora takes a patient in and the case opens with its care plan activated",
  { tag: "@smoke" },
  async ({ page, shell, login, axe }) => {
    const cora = personas.cora;
    const cases = new CasesPage(page, axe);
    const detail = new CaseDetailPage(page, axe);
    const timeline = new TimelineTab(page, axe);
    const patientRef = uniquePatientRef();
    const dischargeDate = daysAgo(1);

    await test.step("Cora signs in and opens the intake from the case list", async () => {
      await signInFromHome(shell, login, cora);
      await shell.openFromNavigation(screen("Cases"));
      await shell.expectScreen(screen("Cases"), cora);
      await cases.expectLoaded();
      await cases.openIntake();
    });

    const caseId = await test.step("the intake opens the case", async () => {
      const created = page.waitForResponse(
        (response) =>
          response.request().method() === "POST" &&
          new URL(response.url()).pathname === "/api/care-management/v1/cases",
      );
      // Typed as a person might: the API normalizes the reference and the diagnosis (J441 is J44.1, COPD).
      await cases.submitIntake({
        patientRef: patientRef.toLowerCase(),
        primaryDiagnosis: "J441",
        dischargeDate,
      });
      const response = await created;
      expect(response.status()).toBe(201);
      const { id } = (await response.json()) as { id: string };
      expect(response.headers().location).toBe(
        `/api/care-management/v1/cases/${id}`,
      );
      await expect(cases.intake).toBeHidden();
      return id;
    });

    await test.step("the case is Active, with the COPD plan activated and nothing resolved yet", async () => {
      await detail.expectCase(caseId, patientRef, {
        templateCode: "copd",
        status: "Active",
      });
      await detail.expectStatus("Active");
      await expect(detail.progress).toHaveAttribute(
        "aria-valuetext",
        `0 of ${String(copdMilestones.length)} milestones resolved`,
      );
    });

    await test.step("the Care plan tab lists the template's milestones, all still to come", async () => {
      await detail.openTab("Care plan");
      await detail.expectCarePlan(caseId);
      for (const title of copdMilestones) {
        await detail.expectMilestone(title, "Upcoming");
      }
      // The case page is an address of its own: a reload reads the case and its plan back through the BFF.
      await page.reload();
      await detail.expectCarePlan(caseId);
      await detail.expectMilestone(copdMilestones[0], "Upcoming");
    });

    await test.step("Insights records the intake and the activation on the case's timeline", async () => {
      await detail.openTab("Timeline");
      await timeline.expectOpen(caseId);
      await timeline.waitForEntry(
        `Case opened, discharged on ${dischargeDate}`,
      );
      await timeline.waitForEntry(
        new RegExp(
          `Care plan copd v\\d+ activated with ${String(copdMilestones.length)} milestones`,
        ),
      );
    });

    await test.step("the caseload lists the new case as Active", async () => {
      await detail.allCasesLink.click();
      await cases.expectLoaded();
      await cases.searchPatientRef(patientRef);
      await expect(cases.row(patientRef)).toContainText("Active");
      await cases.expectLoaded();
    });
  },
);
