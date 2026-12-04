import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";
import { settleAnimations } from "./cases-page.ts";

/**
 * The work queue (/tasks, src/Frontend/src/features/coordination/tasks/TaskQueuePage.tsx, #82): the views, the board
 * of task cards by status, the cards' actions and the task drawer. Locators use roles and accessible names; every
 * method that waits for the queue runs the axe check on it.
 */
export class TasksPage {
  readonly page: Page;
  readonly main: Locator;
  readonly drawer: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.main = page.getByRole("main");
    this.drawer = page.getByRole("dialog");
  }

  /** Opens a view of the queue (`unassigned`, `team`, ...) filtered to one case, as the case's Tasks tab links to it. */
  async gotoCase(caseId: string, view = "team"): Promise<void> {
    await this.page.goto(`/tasks?view=${view}&caseId=${caseId}`);
    await expect(this.page).toHaveURL(
      (url) =>
        url.pathname === "/tasks" && url.searchParams.get("caseId") === caseId,
    );
    await this.expectLoaded();
  }

  /** The queue has loaded: its heading, the view navigation and the board or an empty state. Then the axe check. */
  async expectLoaded(): Promise<void> {
    await expect(
      this.main.getByRole("heading", { level: 1, name: "Tasks" }),
    ).toBeVisible();
    await expect(
      this.main.getByRole("navigation", { name: "Task views" }),
    ).toBeVisible();
    await expect(
      this.column("Open").or(this.main.getByRole("heading", { level: 2 })),
    ).not.toHaveCount(0);
    // No hover or colour transition left on a button just pressed: axe measures the colors at rest.
    await this.page.mouse.move(0, 0);
    await settleAnimations(this.page);
    await this.axe.check(this.page);
  }

  /** A board column, by its status label ("Open", "In progress"). */
  column(status: string): Locator {
    return this.main.getByRole("region", {
      name: new RegExp(`^${status} \\(`),
    });
  }

  /** A task's card, by its title. */
  card(title: string): Locator {
    return this.main.getByRole("article", { name: title });
  }

  /** Waits until the task's card is in a column: the queue polls, and refreshes on each live push. */
  async expectInColumn(title: string, status: string): Promise<void> {
    await expect(
      this.column(status).getByRole("article", { name: title }),
    ).toBeVisible({
      timeout: 45_000,
    });
  }

  /** Takes an action from the task's card ("Start", "Complete"); the success toast names the action. */
  async act(title: string, action: string, toast: string): Promise<void> {
    await this.card(title)
      .getByRole("button", { name: `${action}: ${title}` })
      .click();
    await this.expectToast(toast);
  }

  /** Opens the task's drawer from its card's title. Then the axe check. */
  async openDrawer(title: string): Promise<void> {
    await this.card(title).getByRole("link", { name: title }).click();
    await expect(this.drawer).toBeVisible();
    await expect(
      this.drawer.getByRole("heading", { name: title }),
    ).toBeVisible();
    await expect(
      this.drawer.getByRole("region", { name: "History" }),
    ).toBeVisible();
    // The sheet slides and fades in: axe measures the colors once it is at rest.
    await settleAnimations(this.page);
    await this.axe.check(this.page);
  }

  /** Switches the view with the view navigation ("Assigned to me", "Everyone"). */
  async openView(label: string): Promise<void> {
    await this.main
      .getByRole("navigation", { name: "Task views" })
      .getByRole("link", { name: label })
      .click();
    await expect(
      this.main
        .getByRole("navigation", { name: "Task views" })
        .getByRole("link", { name: label }),
    ).toHaveAttribute("aria-current", "page");
  }

  /** A toast shows, then closes by itself (see AlertsPage.expectToast). */
  async expectToast(text: string | RegExp): Promise<void> {
    const toast = this.page.getByRole("listitem").filter({ hasText: text });
    await expect(toast.first()).toBeVisible();
    await this.page.mouse.move(0, 0);
    await expect(toast).toHaveCount(0, { timeout: 15_000 });
  }
}
