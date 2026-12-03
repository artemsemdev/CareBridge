import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";

/** A reading as the record form takes it. */
export interface Reading {
  /** The type as the Measurement select lists it ("Heart rate"). */
  type: string;
  /** The value as typed ("135"). */
  value: string;
  /** When it was taken, as a `datetime-local` value in UTC (`2026-12-03T09:00`); the form's default (now) without. */
  takenAt?: string;
}

/**
 * The Observations tab of the case page (src/Frontend/src/features/monitoring/observations/ObservationsTab.tsx, #74):
 * the vitals charts with their text summaries and tables, the time range, and the record-observation form with its
 * abnormal-reading notice. Locators use roles and accessible names; every method that waits for the tab runs the axe
 * check on it.
 */
export class ObservationsTab {
  readonly page: Page;
  /** The charts' section, headed "Vitals". */
  readonly vitals: Locator;
  readonly timeRange: Locator;
  readonly form: Locator;
  private readonly main: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.main = page.getByRole("main");
    this.vitals = this.main.getByRole("region", { name: "Vitals" });
    this.timeRange = this.vitals.getByRole("group", { name: "Time range" });
    this.form = this.main.getByRole("form", { name: "Record a reading" });
  }

  /** The chart of a type, by its title ("Heart rate (/min)"): a figure with the chart, its key and its table. */
  chart(title: string): Locator {
    return this.vitals.getByRole("figure", { name: title });
  }

  /** The drawing of a chart: one image, described by the chart's text summary. */
  chartImage(title: string): Locator {
    return this.chart(title).getByRole("img", { name: title });
  }

  /** The tab is open for this case, with its address, the charts' section and the record form. Then the axe check. */
  async expectOpen(caseId: string): Promise<void> {
    await expect(this.page).toHaveURL(
      (url) =>
        url.pathname === `/cases/${caseId}` &&
        url.searchParams.get("tab") === "observations",
    );
    await expect(
      this.vitals.getByRole("heading", { level: 2, name: "Vitals" }),
    ).toBeVisible();
    await expect(this.form).toBeVisible();
    await this.axe.check(this.page);
  }

  /** The case has no readings in the chosen range: the empty state says so. */
  async expectNoReadings(rangeLabel = "7 days"): Promise<void> {
    await expect(
      this.vitals.getByRole("heading", {
        name: `No readings in the last ${rangeLabel}`,
      }),
    ).toBeVisible();
  }

  /** Fills the record form and submits it with "Record reading". */
  async record(reading: Reading): Promise<void> {
    await this.form
      .getByLabel("Measurement")
      .selectOption({ label: reading.type });
    await this.form.getByLabel("Value").fill(reading.value);
    if (reading.takenAt !== undefined) {
      await this.form.getByLabel("Taken at (UTC)").fill(reading.takenAt);
    }
    await this.form.getByRole("button", { name: "Record reading" }).click();
  }

  /**
   * The "Reading recorded" toast shows, then closes by itself (after 4 s). Waiting for it to close keeps the next axe
   * check off a toast that is fading out: its text has partial opacity then, which fails the colour-contrast rule.
   */
  async expectRecordedToast(): Promise<void> {
    const toast = this.page
      .getByRole("listitem")
      .filter({ hasText: "Reading recorded" });
    await expect(toast).toBeVisible();
    // A toast under the pointer stays open (Sonner pauses it on hover), and the toaster's corner is where the form's
    // button was clicked once the alerts panel sits above the form: move the pointer away, as a user's hand would.
    await this.page.mouse.move(0, 0);
    await expect(toast).toHaveCount(0, { timeout: 15_000 });
  }

  /** The form has cleared for the next reading: the submission went through. */
  async expectFormCleared(): Promise<void> {
    await expect(this.form.getByLabel("Value")).toHaveValue("");
    await expect(this.form.getByLabel("Measurement")).toHaveValue("");
  }

  /** The notice of an abnormal reading just recorded: a status titled "Abnormal reading: <severity>". */
  abnormalNotice(): Locator {
    return this.main
      .getByRole("status")
      .filter({ hasText: /^Abnormal reading: / });
  }

  /** Shows the table of a chart's readings with its "Show table" button, which becomes "Hide table". Then the axe check. */
  async showTable(display: string, title: string): Promise<Locator> {
    const chart = this.chart(title);
    await chart
      .getByRole("button", { name: `Show table of ${display} readings` })
      .click();
    await expect(
      chart.getByRole("button", { name: `Hide table of ${display} readings` }),
    ).toHaveAttribute("aria-expanded", "true");
    const table = chart.getByRole("table", {
      name: `${display} readings, newest first`,
    });
    await expect(table).toBeVisible();
    await this.axe.check(this.page);
    return table;
  }

  /** The table row of a reading, by its value and unit as the table shows them ("135 /min"). */
  row(table: Locator, valueWithUnit: string): Locator {
    return table.getByRole("row").filter({
      has: this.page.getByRole("cell", { name: valueWithUnit, exact: true }),
    });
  }

  /** The case's alerts panel at the top of the tab (CaseAlertsPanel, #74/#75), for `alerts.read`. */
  alertsPanel(): Locator {
    return this.main.getByRole("region", { name: "Alerts" });
  }

  /** The panel's item of an alert, by its title. */
  alertItem(title: string): Locator {
    return this.alertsPanel()
      .getByRole("list", { name: "Alerts" })
      .getByRole("listitem")
      .filter({ hasText: title });
  }

  /** The panel says the case has no open alert. */
  async expectNoAlerts(): Promise<void> {
    await expect(
      this.alertsPanel().getByText("No open alerts for this case."),
    ).toBeVisible();
  }

  /** Follows the panel's link to the queue filtered to the case. */
  async openAlertQueue(): Promise<void> {
    await this.alertsPanel()
      .getByRole("link", { name: "View in alert queue" })
      .click();
  }

  /** Chooses a time range ("48 hours", "7 days", "30 days"); the address keeps it (`?range=`). */
  async chooseRange(label: string): Promise<void> {
    const button = this.timeRange.getByRole("button", {
      name: label,
      exact: true,
    });
    await button.click();
    await expect(button).toHaveAttribute("aria-pressed", "true");
  }
}
