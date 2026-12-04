import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";

/** The attribute the dashboard sets on its root once every part (key figures, two trends, workload) has answered. */
export const dashboardReadySelector = "[data-dashboard-ready]";

/**
 * The operations dashboard (/insights, src/Frontend/src/features/insights/dashboard/DashboardPage.tsx, #87): the key
 * figures, each an `article` named by its title, the trends with the date range, and the workload. Locators use roles
 * and accessible names; every method that waits for the dashboard runs the axe check on it.
 */
export class DashboardPage {
  readonly page: Page;
  readonly main: Locator;
  readonly heading: Locator;
  readonly charts: Locator;
  readonly range: Locator;
  /** "Updated 09:30:00 UTC": when Insights computed the key figures (`asOf`). */
  readonly updated: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.main = page.getByRole("main");
    this.heading = this.main.getByRole("heading", {
      level: 1,
      name: "Insights",
    });
    this.charts = this.main.getByRole("figure");
    this.range = this.main.getByRole("group", { name: "Date range" });
    this.updated = this.main.getByText(/^Updated \d{2}:\d{2}:\d{2} UTC$/);
  }

  /** A key figure's card, by its title ("Open alerts"). */
  keyFigure(title: string): Locator {
    return this.main.getByRole("article", { name: title });
  }

  /** The figure of a key figure's card, as a number ("4"; "None" is 0; `NaN` when it is not a number). */
  async keyFigureValue(title: string): Promise<number> {
    // The card's first paragraph is its figure (KpiCard.tsx); the ones after it describe it.
    const text = (
      await this.keyFigure(title).getByRole("paragraph").first().innerText()
    ).trim();
    return text === "None" ? 0 : Number(text);
  }

  /** Opens the dashboard by its address, with the default range (30 days), and waits for it. */
  async goto(): Promise<void> {
    await this.page.goto("/insights");
    await this.expectLoaded();
  }

  /**
   * The dashboard has answered, every part of it: the heading, the time the figures were computed, the six key figures,
   * the three charts (a part that failed would show a problem instead of its chart) and the selected range. Then the
   * axe check.
   */
  async expectLoaded(
    range: "7 days" | "30 days" | "90 days" = "30 days",
  ): Promise<void> {
    await expect(this.page).toHaveURL((url) => url.pathname === "/insights");
    await expect(this.heading).toBeVisible();
    await expect(this.page.locator(dashboardReadySelector)).toBeAttached();
    await expect(this.updated).toBeVisible();
    await expect(this.main.getByRole("article")).toHaveCount(6);
    await expect(this.charts).toHaveCount(3);
    await expect(
      this.range.getByRole("button", { name: range, pressed: true }),
    ).toBeVisible();
    await this.axe.check(this.page);
  }
}
