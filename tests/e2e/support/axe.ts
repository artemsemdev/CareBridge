import { AxeBuilder } from "@axe-core/playwright";
import { expect } from "@playwright/test";
import type { Page, TestInfo } from "@playwright/test";

/** WCAG 2.2 level A and AA, the target of test strategy layer 11. */
const wcagTags = [
  "wcag2a",
  "wcag2aa",
  "wcag21a",
  "wcag21aa",
  "wcag22a",
  "wcag22aa",
] as const;

/** The impacts that fail a test (test strategy layer 11: zero at serious or critical). */
const blockingImpacts = new Set(["serious", "critical"]);

/**
 * The accessibility check of every page a test visits (test strategy layer 11, `@axe-core/playwright`): the page
 * objects call `check` once a page has rendered. Every violation, of any impact, is attached to the test's report;
 * serious and critical ones fail the test. Pages of other origins (the identity provider's login page) are not
 * checked: their markup is the identity provider's.
 */
export class AxeScanner {
  private readonly testInfo: TestInfo;
  private readonly origin: string;

  constructor(testInfo: TestInfo, baseUrl: string) {
    this.testInfo = testInfo;
    this.origin = new URL(baseUrl).origin;
  }

  async check(page: Page): Promise<void> {
    const url = new URL(page.url());
    if (url.origin !== this.origin) {
      return;
    }
    const address = `${url.pathname}${url.search}`;
    const results = await new AxeBuilder({ page })
      .withTags([...wcagTags])
      .analyze();
    if (results.violations.length > 0) {
      await this.testInfo.attach(`axe violations on ${address}`, {
        body: JSON.stringify(results.violations, null, 2),
        contentType: "application/json",
      });
    }
    const blocking = results.violations
      .filter((violation) => blockingImpacts.has(violation.impact ?? ""))
      .map(
        (violation) =>
          `${violation.impact ?? "unknown"} ${violation.id}: ${violation.help} (${violation.nodes
            .map((node) => node.target.join(" "))
            .join(", ")})`,
      );
    expect(
      blocking,
      `serious or critical axe violations on ${address}`,
    ).toEqual([]);
  }
}
