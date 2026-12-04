import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";
import { settleAnimations } from "./cases-page.ts";

/**
 * The case page's Timeline tab (src/Frontend/src/features/insights/timeline/TimelineTab.tsx, #88): the case's events
 * from the insights projections, newest first and grouped by UTC day, the category filter and "Refresh". Every method
 * that waits for the tab runs the axe check on it.
 */
export class TimelineTab {
  readonly page: Page;
  /** The tab's section, headed "Timeline". */
  readonly timeline: Locator;
  readonly filters: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.timeline = page
      .getByRole("main")
      .getByRole("region", { name: "Timeline", exact: true });
    this.filters = this.timeline.getByRole("group", {
      name: "Filter by category",
    });
  }

  /** Opens the tab by its address, with the categories chosen (none: all), and waits for it. */
  async goto(
    caseId: string,
    categories: readonly string[] = [],
  ): Promise<void> {
    const category =
      categories.length === 0 ? "" : `&category=${categories.join(",")}`;
    await this.page.goto(`/cases/${caseId}?tab=timeline${category}`);
    await this.expectOpen(caseId);
  }

  /** The tab is open on the case and its first page has answered (entries or the empty state). Then the axe check. */
  async expectOpen(caseId: string): Promise<void> {
    await expect(this.page).toHaveURL(
      (url) =>
        url.pathname === `/cases/${caseId}` &&
        url.searchParams.get("tab") === "timeline",
    );
    await expect(
      this.timeline.getByRole("heading", { level: 2, name: "Timeline" }),
    ).toBeVisible();
    await expect(
      this.entries()
        .first()
        .or(
          this.timeline.getByRole("heading", { level: 3, name: /^No events/ }),
        ),
    ).toBeVisible();
    // "Refresh" back from disabled, with no transition left: axe measures the colors at rest.
    await expect(
      this.timeline.getByRole("button", { name: "Refreshing…" }),
    ).toHaveCount(0);
    await this.page.mouse.move(0, 0);
    await settleAnimations(this.page);
    await this.axe.check(this.page);
  }

  /** Every entry loaded, newest first: each a list item with its time, category, severity and summary. */
  entries(): Locator {
    return this.timeline.locator("li[data-timeline-entry]");
  }

  /** The entries of one category (`task`, `alert`). */
  entriesOf(category: string): Locator {
    return this.timeline.locator(
      `li[data-timeline-entry][data-category="${category}"]`,
    );
  }

  /** A category filter button ("Tasks", "Alerts", "All"). */
  filter(label: string): Locator {
    return this.filters.getByRole("button", { name: label, exact: true });
  }

  /**
   * Waits until an entry with this text shows, pressing "Refresh" while it does not: insights consumes the events on
   * its own subscription, a few seconds after the contexts publish them.
   */
  async waitForEntry(text: string | RegExp): Promise<Locator> {
    const entry = this.entries().filter({ hasText: text });
    await expect(async () => {
      if ((await entry.count()) === 0) {
        await this.timeline
          .getByRole("button", { name: "Refresh" })
          .click({ timeout: 5_000 });
      }
      await expect(entry.first()).toBeVisible({ timeout: 2_000 });
    }).toPass({ timeout: 60_000, intervals: [2_000] });
    return entry.first();
  }
}
