/// <reference types="node" />
import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { contrastRatio, readTokens } from "@/shared/theme/testing/contrast";

// Read from disk (relative to the Vitest root, src/Frontend): Vitest does not process CSS, so importing the stylesheet
// (even with ?raw) yields an empty string.
const stylesheet = readFileSync("src/app/index.css", "utf8");

/** WCAG 2.2 AA: 4.5:1 for normal text (1.4.3), 3:1 for UI components and graphics (1.4.11). */
const TEXT = 4.5;
const NON_TEXT = 3;

/** [foreground token, background token, minimum ratio]: every pair the components put on screen. */
const pairs: readonly (readonly [string, string, number])[] = [
  ["foreground", "background", TEXT],
  ["card-foreground", "card", TEXT],
  ["popover-foreground", "popover", TEXT],
  ["primary-foreground", "primary", TEXT],
  ["primary", "background", TEXT],
  ["secondary-foreground", "secondary", TEXT],
  ["muted-foreground", "muted", TEXT],
  ["muted-foreground", "background", TEXT],
  ["muted-foreground", "card", TEXT],
  ["accent-foreground", "accent", TEXT],
  ["destructive", "background", TEXT],
  ["destructive", "card", TEXT],
  ["destructive-foreground", "destructive", TEXT],
  ["sidebar-foreground", "sidebar", TEXT],
  ["sidebar-foreground", "sidebar-accent", TEXT],
  ["sidebar-primary-foreground", "sidebar-primary", TEXT],
  ["sidebar-accent-foreground", "sidebar-accent", TEXT],
  ["muted-foreground", "sidebar", TEXT],
  ...["critical", "high", "medium", "info", "success"].flatMap(
    (status) =>
      [
        [`status-${status}`, "background", TEXT],
        [`status-${status}`, "card", TEXT],
        [`status-${status}`, `status-${status}-muted`, TEXT],
        [`status-${status}-foreground`, `status-${status}`, TEXT],
      ] as const,
  ),
  // The focus ring is opaque (#94): it must stand out from every surface a focusable element sits on (WCAG 1.4.11).
  ["ring", "background", NON_TEXT],
  ["ring", "card", NON_TEXT],
  ["ring", "popover", NON_TEXT],
  ["ring", "muted", NON_TEXT],
  ["input", "background", NON_TEXT],
  ["input", "card", NON_TEXT],
  ["sidebar-ring", "sidebar", NON_TEXT],
  ...[1, 2, 3, 4, 5].flatMap(
    (chart) =>
      [
        [`chart-${String(chart)}`, "background", NON_TEXT],
        [`chart-${String(chart)}`, "card", NON_TEXT],
      ] as const,
  ),
];

const themes = [
  { name: "light", tokens: readTokens(stylesheet, ":root") },
  { name: "dark", tokens: readTokens(stylesheet, ".dark") },
] as const;

describe.each(themes)("the $name theme tokens", ({ tokens }) => {
  function token(name: string): string {
    const value = tokens.get(name);
    if (value === undefined) {
      throw new Error(`The theme does not declare --${name}.`);
    }
    return value;
  }

  it.each(pairs)(
    "--%s on --%s has a contrast ratio of at least %d:1",
    (foreground, background, minimum) => {
      expect(
        contrastRatio(token(foreground), token(background)),
      ).toBeGreaterThanOrEqual(minimum);
    },
  );
});

describe("contrastRatio", () => {
  it("is 21:1 for black on white and 1:1 for a color on itself", () => {
    expect(contrastRatio("oklch(0 0 0)", "oklch(1 0 0)")).toBeCloseTo(21, 1);
    expect(contrastRatio("oklch(0.5 0.1 200)", "oklch(0.5 0.1 200)")).toBe(1);
  });

  it("matches the WCAG ratio of a known sRGB pair (#767676 on white is 4.54:1)", () => {
    // #767676 is oklch(0.5659 0 0).
    expect(contrastRatio("oklch(0.5659 0 0)", "oklch(1 0 0)")).toBeCloseTo(
      4.54,
      1,
    );
  });

  it("rejects a color that is not an opaque oklch() value", () => {
    expect(() => contrastRatio("oklch(1 0 0 / 10%)", "oklch(1 0 0)")).toThrow(
      /opaque oklch/,
    );
  });
});
