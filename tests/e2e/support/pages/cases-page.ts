import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";

/**
 * Waits until the page's finite CSS animations have finished, such as the sheet sliding and fading in, so the axe
 * check measures the colors at rest rather than halfway through a fade. Infinite ones (a skeleton's pulse) are left.
 */
export async function settleAnimations(page: Page): Promise<void> {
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

/** What the case page shows of the activated care plan. */
export interface ExpectedCarePlan {
  templateCode: string;
  /** The plan's status label ("Active"). */
  status: string;
}

/** A milestone's state as its badge shows it (src/Frontend/src/features/care-management/components/milestones.ts). */
export type MilestoneStateLabel =
  "Upcoming" | "Due" | "Overdue" | "Completed" | "Skipped" | "Missed";

/**
 * The case page at `/cases/{id}` (src/Frontend/src/features/care-management/case-detail/CaseDetailPage.tsx, #67): the
 * case header above the tabs, the Overview (status actions, key dates, care plan progress) and the Care plan tab (the
 * milestones, complete and skip). Every method that waits for a tab or a dialog runs the axe check on it.
 */
export class CaseDetailPage {
  readonly page: Page;
  readonly heading: Locator;
  /** The case header: the patient reference, the status badge and the facts. */
  readonly header: Locator;
  /** The Overview's status changes (#210), for `cases.write`. */
  readonly statusActions: Locator;
  readonly closeDialog: Locator;
  /** The Overview's key dates, with the hold reason or the outcome. */
  readonly keyDates: Locator;
  readonly tabs: Locator;
  /** The Overview's summary of the care plan. */
  readonly planProgress: Locator;
  /** The Care plan tab's view of the plan. */
  readonly carePlan: Locator;
  readonly milestones: Locator;
  /** The progress bar of the open tab (Overview or Care plan). */
  readonly progress: Locator;
  readonly allCasesLink: Locator;
  private readonly main: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.main = page.getByRole("main");
    this.heading = this.main.getByRole("heading", { level: 1 });
    // `has` is queried inside each header, so it starts from the page, not from `main`.
    this.header = this.main
      .locator("header")
      .filter({ has: page.getByRole("heading", { level: 1 }) });
    this.statusActions = this.main.getByRole("region", {
      name: "Case status actions",
    });
    this.closeDialog = page.getByRole("dialog", { name: "Close case" });
    this.keyDates = this.main.getByRole("region", { name: "Key dates" });
    this.tabs = this.main.getByRole("tablist", { name: "Case sections" });
    this.planProgress = this.main.getByRole("region", {
      name: "Care plan progress",
    });
    this.carePlan = this.main.getByRole("region", {
      name: "Care plan",
      exact: true,
    });
    this.milestones = this.carePlan.getByRole("list", {
      name: "Milestones by due date",
    });
    this.progress = this.main.getByRole("progressbar", {
      name: "Care plan progress",
    });
    this.allCasesLink = this.main.getByRole("link", { name: "All cases" });
  }

  /** The value of a term in the case header's facts ("Primary diagnosis", "Care plan template"). */
  private fact(term: string): Locator {
    return this.main
      .getByRole("term")
      .filter({ hasText: term })
      .locator("xpath=following-sibling::dd[1]");
  }

  /** The tab with this name ("Overview", "Care plan"). */
  tab(name: string): Locator {
    return this.tabs.getByRole("tab", { name, exact: true });
  }

  /** The page shows this case on its Overview, with its activated care plan and its milestones. Then the axe check. */
  async expectCase(
    caseId: string,
    patientRef: string,
    plan: ExpectedCarePlan,
  ): Promise<void> {
    await expect(this.page).toHaveURL(
      (url) => url.pathname === `/cases/${caseId}`,
    );
    await expect(this.heading).toHaveText(patientRef);
    await expect(this.fact("Care plan template")).toHaveText(
      new RegExp(`^${plan.templateCode}, version \\d+$`),
    );
    await expect(this.tab("Overview")).toHaveAttribute("aria-selected", "true");
    await expect(this.planProgress).toContainText(`${plan.status} plan`);
    await expect(this.progress).toHaveAttribute(
      "aria-valuetext",
      /^\d+ of [1-9]\d* milestones resolved$/,
    );
    await this.axe.check(this.page);
  }

  /** The header's status badge shows this status label ("Active", "On hold", "Closed"). */
  async expectStatus(label: string): Promise<void> {
    await expect(this.header.getByText(label, { exact: true })).toBeVisible();
  }

  /** Closes the case from the Overview: "Close case", then the outcome (its label) in the dialog, checked by axe. */
  async closeCase(outcome: string): Promise<void> {
    await this.statusActions
      .getByRole("button", { name: "Close case", exact: true })
      .click();
    await expect(this.closeDialog).toBeVisible();
    await settleAnimations(this.page);
    await this.axe.check(this.page);
    await this.closeDialog
      .getByLabel("Outcome")
      .selectOption({ label: outcome });
    await this.closeDialog
      .getByRole("button", { name: "Close case", exact: true })
      .click();
    await expect(this.closeDialog).toBeHidden();
  }

  /** Opens a tab by clicking it; the address keeps it (`?tab=`). */
  async openTab(name: string): Promise<void> {
    await this.tab(name).click();
    await expect(this.tab(name)).toHaveAttribute("aria-selected", "true");
  }

  /** The Care plan tab shows the plan's milestones, and its address says so. Then the axe check. */
  async expectCarePlan(caseId: string): Promise<void> {
    await expect(this.page).toHaveURL(
      (url) =>
        url.pathname === `/cases/${caseId}` &&
        url.searchParams.get("tab") === "care-plan",
    );
    await expect(this.tab("Care plan")).toHaveAttribute(
      "aria-selected",
      "true",
    );
    await expect(this.milestones.getByRole("listitem").first()).toBeVisible();
    await this.axe.check(this.page);
  }

  /** The milestone with this title in the Care plan tab. */
  milestone(title: string): Locator {
    return this.milestones.getByRole("listitem").filter({
      has: this.page.getByRole("heading", { name: title, exact: true }),
    });
  }

  /** Completes an open milestone with its Complete button. */
  async completeMilestone(title: string): Promise<void> {
    await this.milestone(title)
      .getByRole("button", { name: `Complete ${title}`, exact: true })
      .click();
  }

  /** The milestone shows this state; a resolved one no longer offers Complete or Skip. */
  async expectMilestone(
    title: string,
    state: MilestoneStateLabel,
  ): Promise<void> {
    const milestone = this.milestone(title);
    await expect(milestone.getByText(state, { exact: true })).toBeVisible();
    if (state === "Completed" || state === "Skipped" || state === "Missed") {
      await expect(milestone.getByRole("button")).toHaveCount(0);
    }
  }
}
