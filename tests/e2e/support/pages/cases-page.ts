import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";

/**
 * Waits until the page's finite CSS animations have finished, such as the sheet sliding and fading in, so the axe
 * check measures the colors at rest rather than halfway through a fade. Infinite ones (a skeleton's pulse) are left.
 */
async function settleAnimations(page: Page): Promise<void> {
  await page.evaluate(() =>
    Promise.all(
      document
        .getAnimations()
        .filter(
          (animation) => animation.effect?.getTiming().iterations !== Infinity,
        )
        // A canceled animation (its element removed) rejects; it has settled too.
        .map((animation) => animation.finished.catch(() => undefined)),
    ),
  );
}

/** What the intake form asks for (src/Frontend/src/features/care-management/intake/CaseIntakeForm.tsx). */
export interface CaseIntake {
  patientRef: string;
  primaryDiagnosis: string;
  /** An ISO date, `YYYY-MM-DD`. */
  dischargeDate: string;
}

/**
 * The case list at `/cases` and its intake sheet (src/Frontend/src/features/care-management/cases/CaseListPage.tsx,
 * intake/NewCaseSheet.tsx). Locators use roles and accessible names; every method that waits for a page or a dialog
 * runs the axe check on it.
 */
export class CasesPage {
  readonly page: Page;
  readonly table: Locator;
  readonly newCaseButton: Locator;
  readonly intake: Locator;
  readonly patientRefSearch: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    const main = page.getByRole("main");
    this.table = main.getByRole("table", {
      name: "Cases, newest discharge first",
    });
    this.newCaseButton = main.getByRole("button", { name: "New case" });
    this.intake = page.getByRole("dialog", { name: "New case" });
    this.patientRefSearch = main.getByRole("searchbox", {
      name: "Patient reference",
    });
  }

  /** The status filter's toggle for this status label ("Active", "On hold"). */
  statusFilter(label: string): Locator {
    return this.page
      .getByRole("main")
      .getByRole("group", { name: "Filter by status" })
      .getByRole("button", { name: label, exact: true });
  }

  /** The list has loaded (the table, or an empty state), then the axe check. */
  async expectLoaded(): Promise<void> {
    await expect(
      this.table.or(this.page.getByRole("main").getByText(/^No cases/)),
    ).toBeVisible();
    await this.axe.check(this.page);
  }

  /** Opens the intake sheet from "New case" and checks it. */
  async openIntake(): Promise<void> {
    await this.newCaseButton.click();
    await expect(this.intake).toBeVisible();
    await expect(this.intake.getByLabel("Patient reference")).toBeFocused();
    await settleAnimations(this.page);
    await this.axe.check(this.page);
  }

  /** Fills the intake form and submits it with "Open case". */
  async submitIntake(intake: CaseIntake): Promise<void> {
    await this.intake.getByLabel("Patient reference").fill(intake.patientRef);
    await this.intake
      .getByLabel("Primary diagnosis")
      .fill(intake.primaryDiagnosis);
    await this.intake.getByLabel("Discharge date").fill(intake.dischargeDate);
    await this.intake.getByRole("button", { name: "Open case" }).click();
  }

  /** Searches the list by the start of a patient reference; the search applies once typing pauses. */
  async searchPatientRef(patientRef: string): Promise<void> {
    await this.patientRefSearch.fill(patientRef);
    await expect(this.page).toHaveURL(
      (url) => url.searchParams.get("patientRef") === patientRef,
    );
  }

  /** The table's row of the case with this patient reference. */
  row(patientRef: string): Locator {
    return this.table
      .getByRole("row")
      .filter({ has: this.page.getByRole("link", { name: patientRef }) });
  }
}

/** What the case summary shows of the activated care plan. */
export interface ExpectedCarePlan {
  templateCode: string;
  status: string;
}

/**
 * The case page at `/cases/{id}` (src/Frontend/src/features/care-management/case-detail/CaseSummary.tsx, minimal until
 * #67): the case header and the summary of its care plan.
 */
export class CaseDetailPage {
  readonly page: Page;
  readonly heading: Locator;
  readonly carePlan: Locator;
  readonly allCasesLink: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    const main = page.getByRole("main");
    this.heading = main.getByRole("heading", { level: 1 });
    this.carePlan = main.getByRole("region", { name: "Care plan" });
    this.allCasesLink = main.getByRole("link", { name: "All cases" });
  }

  /** The value of a term in a description list of the region ("Template", "Plan status", "Milestones"). */
  private definition(region: Locator, term: string): Locator {
    return region
      .getByRole("term")
      .filter({ hasText: term })
      .locator("xpath=following-sibling::dd[1]");
  }

  /** The page shows this case, with its activated care plan and at least one milestone. Then the axe check. */
  async expectCase(
    caseId: string,
    patientRef: string,
    plan: ExpectedCarePlan,
  ): Promise<void> {
    await expect(this.page).toHaveURL(
      (url) => url.pathname === `/cases/${caseId}`,
    );
    await expect(this.heading).toHaveText(patientRef);
    await expect(this.definition(this.carePlan, "Template")).toHaveText(
      new RegExp(`^${plan.templateCode}, version \\d+$`),
    );
    await expect(this.definition(this.carePlan, "Plan status")).toHaveText(
      plan.status,
    );
    await expect(this.definition(this.carePlan, "Milestones")).toHaveText(
      /^[1-9]\d*$/,
    );
    await this.axe.check(this.page);
  }
}
