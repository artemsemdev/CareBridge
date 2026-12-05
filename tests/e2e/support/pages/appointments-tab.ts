import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";

/** What the propose form takes; the other fields keep their defaults (a follow-up visit tomorrow, 30 minutes). */
export interface ProposedAppointment {
  type?: "Follow-up visit" | "Lab work" | "Specialist visit";
  location?: string;
  durationMinutes?: number;
}

/**
 * The case page's Appointments tab (src/Frontend/src/features/coordination/appointments/CaseAppointmentsTab.tsx, #82):
 * the list in start order, the propose form and the actions. Every method that waits for the tab runs the axe check.
 */
export class AppointmentsTab {
  readonly page: Page;
  readonly panel: Locator;
  readonly form: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.panel = page.getByRole("tabpanel", { name: "Appointments" });
    this.form = this.panel.getByRole("form", {
      name: "Propose an appointment",
    });
  }

  /** The tab is open on the case and its list has loaded. Then the axe check. */
  async expectOpen(caseId: string): Promise<void> {
    await expect(this.page).toHaveURL(
      (url) =>
        url.pathname === `/cases/${caseId}` &&
        url.searchParams.get("tab") === "appointments",
    );
    await expect(
      this.panel.getByRole("heading", { level: 2, name: "Appointments" }),
    ).toBeVisible();
    await expect(
      this.items().or(
        this.panel.getByRole("heading", { name: "No appointments" }),
      ),
    ).not.toHaveCount(0);
    await this.axe.check(this.page);
  }

  /** The appointments, in start order. */
  items(): Locator {
    return this.panel.locator("li[data-appointment-id]");
  }

  /** The appointment whose list item shows this text, such as its unique location. */
  item(text: string): Locator {
    return this.items().filter({ hasText: text });
  }

  /**
   * Waits until the appointment offers an action, reading the list again while it does not: the list decides some
   * actions on the clock ("Mark no-show" once the start has passed), and that clock ticks once a minute.
   */
  async waitForAction(item: Locator, action: string): Promise<void> {
    const button = item.getByRole("button", {
      name: new RegExp(`^${action}:`),
    });
    await expect(async () => {
      if ((await button.count()) === 0) {
        await this.page.reload();
      }
      await expect(button).toBeVisible({ timeout: 2_000 });
    }).toPass({ timeout: 30_000, intervals: [2_000] });
    await this.axe.check(this.page);
  }

  /** Proposes an appointment through the form; it then shows in the list as Proposed. */
  async propose(appointment: ProposedAppointment): Promise<Locator> {
    await this.panel
      .getByRole("button", { name: "Propose appointment" })
      .click();
    await expect(this.form).toBeVisible();
    if (appointment.type !== undefined) {
      await this.form
        .getByLabel("Type")
        .selectOption({ label: appointment.type });
    }
    if (appointment.durationMinutes !== undefined) {
      await this.form
        .getByLabel("Duration (minutes)")
        .fill(String(appointment.durationMinutes));
    }
    if (appointment.location !== undefined) {
      await this.form
        .getByLabel("Location (optional)")
        .fill(appointment.location);
    }
    await this.axe.check(this.page);
    await this.form
      .getByRole("button", { name: "Propose appointment" })
      .click();
    await this.expectToast("Appointment proposed");
    await expect(this.form).toBeHidden();
    const item = this.items().filter({ hasText: appointment.location ?? "" });
    await expect(item).toHaveCount(1);
    await expect(item).toContainText("Proposed");
    return item;
  }

  /** Takes an action on an appointment ("Book", "Complete"); the toast names it, the status follows. */
  async act(
    item: Locator,
    action: string,
    toast: string,
    status: string,
  ): Promise<void> {
    await item.getByRole("button", { name: new RegExp(`^${action}:`) }).click();
    await this.expectToast(toast);
    await expect(item).toContainText(status);
    await expect(
      item.getByRole("button", { name: new RegExp(`^${action}:`) }),
    ).toHaveCount(0);
  }

  /** A toast shows, then closes by itself (see AlertsPage.expectToast). */
  async expectToast(text: string | RegExp): Promise<void> {
    const toast = this.page.getByRole("listitem").filter({ hasText: text });
    await expect(toast.first()).toBeVisible();
    await this.page.mouse.move(0, 0);
    await expect(toast).toHaveCount(0, { timeout: 15_000 });
  }
}
