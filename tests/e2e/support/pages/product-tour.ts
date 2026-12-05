import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";
import type { Persona } from "../personas.ts";

/**
 * The product tour (src/Frontend/src/shared/tour/ProductTour.tsx, #100): a non-modal dialog per step, named by the
 * step's title, with Back, Next (Finish on the last step) and "End the tour". The user menu starts it again. Every
 * method that waits for a step runs the axe check on the page with the step open.
 */
export class ProductTour {
  readonly page: Page;
  readonly dialog: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.dialog = page
      .getByRole("dialog")
      .filter({ hasText: /Product tour · Step \d+ of \d+/ });
  }

  /**
   * The tour shows this step: its title as the dialog's name and "Step n of total". Then the axe check, with the
   * pointer moved off the step: after a click on Next it rests on the button, and axe would measure the contrast of the
   * shared button's hover colour (`hover:bg-primary/80`, src/Frontend/src/shared/ui/button.tsx) instead of the step.
   */
  async expectStep(title: string, step: number, total: number): Promise<void> {
    await expect(this.dialog).toHaveAccessibleName(title);
    await expect(this.dialog).toContainText(
      `Product tour · Step ${String(step)} of ${String(total)}`,
    );
    await this.page.mouse.move(0, 0);
    await this.axe.check(this.page);
  }

  /** The tour's keyboard focus is on Next (or Finish): the step can be read and moved on without a mouse. */
  async expectFocusOnNext(): Promise<void> {
    await expect(
      this.dialog.getByRole("button", { name: /^(Next|Finish)$/ }),
    ).toBeFocused();
  }

  async next(): Promise<void> {
    await this.dialog.getByRole("button", { name: "Next" }).click();
  }

  async finish(): Promise<void> {
    await this.dialog.getByRole("button", { name: "Finish" }).click();
  }

  /** Dismisses the tour from the keyboard. */
  async dismissWithEscape(): Promise<void> {
    await this.page.keyboard.press("Escape");
  }

  async expectClosed(): Promise<void> {
    await expect(this.dialog).toBeHidden();
  }

  /** Starts the tour again from the user menu. */
  async startFromUserMenu(persona: Persona): Promise<void> {
    await this.page
      .getByRole("banner")
      .getByRole("button", {
        name: `${persona.displayName} ${persona.roleLabel}`,
      })
      .click();
    await this.page
      .getByRole("menuitem", { name: "Take the product tour" })
      .click();
  }
}
