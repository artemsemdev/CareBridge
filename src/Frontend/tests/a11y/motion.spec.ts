/// <reference lib="dom" />
import { expect, test } from "@playwright/test";
import type { Locator } from "@playwright/test";
import { openStory } from "./stories.ts";

// prefers-reduced-motion (#94, docs/accessibility.md; WCAG 2.3.3 is AAA, but the issue asks for it, and 2.2.2 covers
// the skeletons' endless pulse): with the preference set, nothing animates or transitions (src/app/index.css); without
// it, the same elements do, so the tests prove the media query is what stops them.

/** The longest animation and transition of an element, in milliseconds. */
async function motionOf(locator: Locator) {
  return locator.evaluate((element) => {
    const style = getComputedStyle(element);
    const longest = (value: string) =>
      Math.max(
        ...value
          .split(",")
          .map((part) =>
            part.trim().endsWith("ms")
              ? Number.parseFloat(part)
              : Number.parseFloat(part) * 1000,
          ),
      );
    return {
      animation:
        style.animationName === "none"
          ? 0
          : longest(style.animationDuration) *
            (style.animationIterationCount === "infinite"
              ? Number.POSITIVE_INFINITY
              : Number.parseFloat(style.animationIterationCount)),
      transition: longest(style.transitionDuration),
    };
  });
}

test.describe("with prefers-reduced-motion: reduce", () => {
  test.use({ reducedMotion: "reduce" });

  test("a dialog opens without its fade and zoom", async ({ page }) => {
    await openStory(page, "ui-dialog--confirmation");
    await page.getByRole("button", { name: "Close case" }).click();
    const motion = await motionOf(page.getByRole("dialog"));
    expect(motion.animation).toBeLessThanOrEqual(0.01);
  });

  test("a sheet opens without sliding in", async ({ page }) => {
    await openStory(page, "ui-sheet--open-and-close");
    await page.getByRole("button", { name: "Case details" }).click();
    const motion = await motionOf(page.getByRole("dialog"));
    expect(motion.animation).toBeLessThanOrEqual(0.01);
    expect(motion.transition).toBeLessThanOrEqual(0.01);
  });

  test("the loading skeletons do not pulse", async ({ page }) => {
    await openStory(page, "states-loading-skeleton--list");
    const motion = await motionOf(page.locator("[data-slot=skeleton]").first());
    expect(motion.animation).toBeLessThanOrEqual(0.01);
  });

  test("buttons and the sidebar do not transition", async ({ page }) => {
    await openStory(page, "shell-appshell--cora");
    expect(
      (await motionOf(page.getByRole("button", { name: /Go to/ }))).transition,
    ).toBeLessThanOrEqual(0.01);
    expect(
      (await motionOf(page.locator("[data-slot=sidebar-gap]"))).transition,
    ).toBeLessThanOrEqual(0.01);
  });
});

test.describe("without the preference", () => {
  test.use({ reducedMotion: "no-preference" });

  test("the same elements do animate (the media query is what stops them)", async ({
    page,
  }) => {
    await openStory(page, "states-loading-skeleton--list");
    expect(
      (await motionOf(page.locator("[data-slot=skeleton]").first())).animation,
    ).toBe(Number.POSITIVE_INFINITY);
    await openStory(page, "shell-appshell--cora");
    expect(
      (await motionOf(page.locator("[data-slot=sidebar-gap]"))).transition,
    ).toBeGreaterThan(0);
  });
});
