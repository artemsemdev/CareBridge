import { readFile } from "node:fs/promises";
import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";
import { settleAnimations } from "./cases-page.ts";

/** A file the explorer exported: the name the browser saved it under and its text. */
export interface ExportedFile {
  fileName: string;
  text: string;
}

/**
 * The audit explorer at `/audit` (src/Frontend/src/features/audit/explorer/AuditLogPage.tsx, #88): the hash chain's
 * status (auditor), the filters, the export of a case's trail (auditor), the records and a record's detail sheet.
 * Locators use roles and accessible names; every method that waits for the page or the sheet runs the axe check.
 */
export class AuditLogPage {
  readonly page: Page;
  readonly main: Locator;
  readonly heading: Locator;
  /** The chain's card, for `audit.verify`. */
  readonly chain: Locator;
  readonly filters: Locator;
  readonly exportButton: Locator;
  /** The detail sheet of the record in the address (`?record=`). */
  readonly sheet: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.main = page.getByRole("main");
    this.heading = this.main.getByRole("heading", {
      level: 1,
      name: "Audit log",
    });
    this.chain = this.main.getByRole("region", { name: "Hash chain" });
    this.filters = this.main.getByRole("search", {
      name: "Filter the audit log",
    });
    this.exportButton = this.main.getByRole("button", {
      name: "Export the case's audit trail (CSV)",
    });
    this.sheet = page.getByRole("dialog", { name: /^Audit record/ });
  }

  /** The records loaded, newest first: one table row each. */
  rows(): Locator {
    return this.main.locator("tr[data-audit-record]");
  }

  /** Opens the explorer by its address and waits for it. */
  async goto(): Promise<void> {
    await this.page.goto("/audit");
    await this.expectLoaded();
  }

  /** The explorer has answered: its heading and the records, or the empty state. Then the axe check. */
  async expectLoaded(): Promise<void> {
    await expect(this.page).toHaveURL((url) => url.pathname === "/audit");
    await expect(this.heading).toBeVisible();
    await expect(
      this.rows()
        .first()
        .or(this.main.getByRole("heading", { level: 3, name: /^No records/ })),
    ).toBeVisible();
    // The chain's check (auditor) has answered and "Verify again" has faded back from disabled: axe measures the colors
    // at rest.
    await expect(
      this.chain.getByRole("button", { name: "Verifying…" }),
    ).toHaveCount(0, { timeout: 30_000 });
    await this.page.mouse.move(0, 0);
    await settleAnimations(this.page);
    await this.axe.check(this.page);
  }

  /** The chain verified: the badge, and when it was checked. */
  async expectChainVerified(): Promise<void> {
    await expect(this.chain.getByText("Chain verified")).toBeVisible({
      timeout: 30_000,
    });
    await expect(this.chain).toContainText(
      /Checked \d{1,2} \w{3} \d{4}, \d{2}:\d{2}:\d{2} UTC/,
    );
  }

  /** Filters the records to a case through the form; the address keeps it. */
  async filterByCase(caseId: string): Promise<void> {
    await this.filters.getByLabel("Case ID").fill(caseId);
    await this.filters.getByRole("button", { name: "Apply filters" }).click();
    await expect(this.page).toHaveURL(
      (url) => url.searchParams.get("caseId") === caseId,
    );
    await this.expectLoaded();
  }

  /** Opens a record's detail sheet from its row, by the event's short name ("case-opened"). Then the axe check. */
  async openRecord(event: string): Promise<void> {
    await this.rows()
      .getByRole("link", { name: new RegExp(`^${event}, record \\d+$`) })
      .first()
      .click();
    await expect(
      this.sheet.getByRole("region", { name: "Payload" }),
    ).toBeVisible();
    await settleAnimations(this.page);
    await this.axe.check(this.page);
  }

  /** Exports the filtered case's trail and returns the file the browser saved. */
  async exportTrail(): Promise<ExportedFile> {
    const download = this.page.waitForEvent("download");
    await this.exportButton.click();
    const file = await download;
    const path = await file.path();
    return {
      fileName: file.suggestedFilename(),
      text: await readFile(path, "utf8"),
    };
  }
}
