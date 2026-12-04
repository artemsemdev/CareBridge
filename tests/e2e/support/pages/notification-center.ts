import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";
import { settleAnimations } from "./cases-page.ts";

/**
 * The notification center (src/Frontend/src/features/notifications/center/, #82): the header's bell with the unread
 * count, its panel, and the inbox page (/inbox). Other tests' alerts notify the same users, so a test reads only its
 * own notification (by its case id) and never an exact count. Every method that waits for a panel or page runs the axe
 * check.
 */
export class NotificationCenter {
  readonly page: Page;
  readonly bell: Locator;
  readonly panel: Locator;
  readonly main: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.bell = page
      .getByRole("banner")
      .getByRole("button", { name: /^Notifications/ });
    // Exact: the toaster's region is "Notifications alt+T".
    this.panel = page.getByRole("region", {
      name: "Notifications",
      exact: true,
    });
    this.main = page.getByRole("main");
  }

  /** The bell's name says there are unread notifications ("Notifications, 3 unread"). */
  async expectUnread(): Promise<void> {
    await expect(this.bell).toHaveAccessibleName(
      /^Notifications, (\d+|99\+) unread$/,
      { timeout: 45_000 },
    );
  }

  /** Opens the bell's panel. Then the axe check. */
  async openPanel(): Promise<void> {
    await this.bell.click();
    await expect(this.panel).toBeVisible();
    await expect(
      this.panel.locator("li[data-notification-id]").first(),
    ).toBeVisible();
    // The popover zooms and fades in: axe measures the colors once it is at rest.
    await settleAnimations(this.page);
    await this.axe.check(this.page);
  }

  /** A notification in `scope` (the panel or the inbox), by its case. */
  entry(scope: Locator, caseId: string): Locator {
    return scope
      .locator("li[data-notification-id]")
      .filter({ hasText: caseId });
  }

  /** Opens the inbox page, unread only or all. Then the axe check. */
  async gotoInbox(unreadOnly = false): Promise<void> {
    await this.page.goto(unreadOnly ? "/inbox?unread=true" : "/inbox");
    await expect(
      this.main.getByRole("heading", { level: 1, name: "Inbox" }),
    ).toBeVisible();
    await expect(
      this.main
        .locator("li[data-notification-id]")
        .first()
        .or(this.main.getByRole("heading", { name: "No notifications" })),
    ).toBeVisible();
    await this.axe.check(this.page);
  }

  /** Marks a notification read with its own button; it is then no longer highlighted. */
  async markRead(entry: Locator): Promise<void> {
    await expect(entry).toHaveAttribute("data-unread", "");
    await entry.getByRole("button", { name: /^Mark read:/ }).click();
    await expect(entry).not.toHaveAttribute("data-unread");
    await expect(
      entry.getByRole("button", { name: /^Mark read:/ }),
    ).toHaveCount(0);
  }
}
