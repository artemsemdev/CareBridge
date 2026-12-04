import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";

/**
 * The alert queue (/alerts, src/Frontend/src/features/monitoring/alerts/AlertQueuePage.tsx, #75): the filters, the
 * table of alerts in triage order, the triage actions, the resolve dialog and the keyboard shortcuts. Locators use
 * roles and accessible names; every method that waits for the queue runs the axe check on it.
 */
export class AlertsPage {
  readonly page: Page;
  readonly main: Locator;
  readonly table: Locator;
  readonly resolveDialog: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.main = page.getByRole("main");
    this.table = this.main.getByRole("table", {
      name: /^Alerts, most severe first/,
    });
    this.resolveDialog = page.getByRole("dialog", { name: "Resolve alert" });
  }

  /** Opens the queue filtered to one case, as the case page's "View in alert queue" link does. */
  async gotoCase(caseId: string): Promise<void> {
    await this.page.goto(`/alerts?caseId=${caseId}`);
    await this.expectOpenForCase(caseId);
  }

  /** The queue shows one case's alerts: the address, the heading, the case filter and the table. Then the axe check. */
  async expectOpenForCase(caseId: string): Promise<void> {
    await expect(this.page).toHaveURL(
      (url) =>
        url.pathname === "/alerts" && url.searchParams.get("caseId") === caseId,
    );
    await expect(
      this.main.getByRole("heading", { level: 1, name: "Alerts" }),
    ).toBeVisible();
    await expect(
      this.main.getByRole("button", { name: "One case only: show every case" }),
    ).toBeVisible();
    await expect(this.table).toBeVisible();
    await this.axe.check(this.page);
  }

  /** The table's alert rows, in the queue's order. */
  rows(): Locator {
    return this.table.locator("tbody tr");
  }

  /** The row of an alert, by its title. */
  row(title: string): Locator {
    return this.rows().filter({ hasText: title });
  }

  /** The queue's alerts are these titles, in this order. */
  async expectTitles(titles: readonly string[]): Promise<void> {
    await expect(this.rows()).toHaveCount(titles.length);
    for (const [index, title] of titles.entries()) {
      await expect(this.rows().nth(index)).toContainText(title);
    }
  }

  /** An alert's status as its row shows it ("Open", "Acknowledged"). */
  async expectStatus(title: string, status: string): Promise<void> {
    await expect(this.row(title).getByRole("cell").nth(3)).toContainText(
      status,
    );
  }

  /** Acknowledges an alert with its row's button; the success toast names it. */
  async acknowledge(title: string): Promise<void> {
    await this.row(title)
      .getByRole("button", { name: `Acknowledge: ${title}` })
      .click();
    await this.expectToast("Alert acknowledged");
    await this.expectStatus(title, "Acknowledged");
  }

  /** Resolves an alert with a note through its row's button and the dialog; it then leaves the default view. */
  async resolve(title: string, note: string): Promise<void> {
    await this.row(title)
      .getByRole("button", { name: `Resolve: ${title}` })
      .click();
    await this.fillResolveNote(note);
    await this.resolveDialog
      .getByRole("button", { name: "Resolve alert" })
      .click();
    await expect(this.resolveDialog).toBeHidden();
    await this.expectToast("Alert resolved");
    await expect(this.row(title)).toHaveCount(0);
  }

  /** Types the note in the open resolve dialog, which names the alert. */
  async fillResolveNote(note: string): Promise<void> {
    await expect(this.resolveDialog).toBeVisible();
    const field = this.resolveDialog.getByLabel("Resolution note");
    await expect(field).toBeFocused();
    await field.fill(note);
  }

  /**
   * A toast shows, then closes by itself. Waiting for it to close keeps the next axe check off a toast that is fading
   * out (partial opacity fails the colour-contrast rule). The pointer moves away first: Sonner keeps a toast under it
   * open.
   */
  async expectToast(text: string | RegExp): Promise<void> {
    const toast = this.page.getByRole("listitem").filter({ hasText: text });
    await expect(toast.first()).toBeVisible();
    await this.page.mouse.move(0, 0);
    await expect(toast).toHaveCount(0, { timeout: 15_000 });
  }

  /** The row that holds the keyboard focus. */
  focusedRow(): Locator {
    return this.table.locator("tbody tr:focus");
  }
}
