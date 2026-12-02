import axeCore from "axe-core";
import type { AxeResults, Result, RunOptions } from "axe-core";
import type { SyncMatcherResult } from "vitest";

/**
 * Rules that cannot give a meaningful result in jsdom, which has no layout or paint. The Storybook and Playwright axe
 * checks (#52, #56) run them in a real browser.
 */
const rulesNeedingABrowser: NonNullable<RunOptions["rules"]> = {
  "color-contrast": { enabled: false },
};

/**
 * Runs axe-core (WCAG 2.2 A and AA plus best practices) on a rendered element, usually the `container` returned by
 * `renderWithProviders`. Assert the result with `expect(results).toHaveNoViolations()`.
 *
 * Pass `options` to narrow or extend a single check, for example `{ rules: { region: { enabled: false } } }` for a
 * component rendered outside a page landmark. Rules turned off this way are reviewed like any other code.
 */
export async function axe(
  element: Element,
  options: RunOptions = {},
): Promise<AxeResults> {
  return axeCore.run(element, {
    ...options,
    rules: { ...rulesNeedingABrowser, ...options.rules },
  });
}

function describeViolation(violation: Result): string {
  const targets = violation.nodes
    .map((node) => `    - ${node.target.join(" ")}`)
    .join("\n");
  return `  [${violation.impact ?? "unknown"}] ${violation.id}: ${violation.help}\n    ${violation.helpUrl}\n${targets}`;
}

/** `expect(await axe(container)).toHaveNoViolations()`: fails on any axe violation, whatever its impact. */
export function toHaveNoViolations(received: AxeResults): SyncMatcherResult {
  const { violations } = received;
  return {
    pass: violations.length === 0,
    message: () =>
      violations.length === 0
        ? "Expected axe violations, but there were none."
        : `Expected no axe violations, but found ${String(violations.length)}:\n${violations.map(describeViolation).join("\n")}`,
  };
}

declare module "vitest" {
  interface Matchers<R> {
    /** Fails when the axe-core results (from `axe()`) contain any violation. */
    toHaveNoViolations: () => R;
  }
}
