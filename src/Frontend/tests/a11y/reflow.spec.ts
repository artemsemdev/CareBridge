/// <reference lib="dom" />
import { expect, test } from "@playwright/test";
import type { Page } from "@playwright/test";
import { axeViolations, openStory, stories } from "./stories.ts";

// WCAG 1.4.10 (reflow) and 1.4.4 (resize text), for every story (#94, docs/accessibility.md):
//
// - 320 CSS px wide, what a 1280 px window shows at 400 % zoom: nothing may need scrolling sideways, except a data
//   table or chart inside its own scrolling container (allowed by 1.4.10). axe (WCAG 2.2 A and AA) runs at this width
//   too, where it meets what the 1280 px Storybook tests do not: a table container that scrolls, a target that gets
//   small.
// - 640 CSS px, the same window at 200 % zoom.
//
// Light theme only: the theme changes colours, not the layout, and the Storybook tests check both themes' colours.

/**
 * How far the page scrolls sideways, and what sticks out (to name it in the failure): elements, and text that
 * overflows its own element (a word wider than a narrow column), which no element's box shows.
 */
async function horizontalOverflow(page: Page) {
  return page.evaluate(() => {
    const root = document.documentElement;
    const overflow = root.scrollWidth - root.clientWidth;
    const culprits: string[] = [];
    if (overflow > 0) {
      for (const element of document.querySelectorAll<HTMLElement>("body *")) {
        const rect = element.getBoundingClientRect();
        if (rect.right > root.clientWidth && rect.width > 0) {
          culprits.push(
            `<${element.tagName.toLowerCase()} class="${element.className}"> ends at ${rect.right.toFixed(1)} px`,
          );
        }
      }
      const texts = document.createTreeWalker(
        document.body,
        NodeFilter.SHOW_TEXT,
      );
      const range = document.createRange();
      for (
        let text = texts.nextNode();
        text !== null;
        text = texts.nextNode()
      ) {
        range.selectNodeContents(text);
        const rect = range.getBoundingClientRect();
        if (rect.right > root.clientWidth && rect.width > 0) {
          culprits.push(
            `text "${text.textContent?.slice(0, 40) ?? ""}" ends at ${rect.right.toFixed(1)} px`,
          );
        }
      }
    }
    return { overflow, culprits: culprits.slice(0, 3) };
  });
}

for (const story of stories) {
  test(`${story.title}: ${story.name}`, async ({ page }) => {
    // Rendered once at 320 px (its play function, if any, runs at that width), then the window is widened: the layout
    // follows the width (media queries, the sidebar's mobile mode) without a second render.
    await page.setViewportSize({ width: 320, height: 640 });
    await openStory(page, story.id);
    expect(
      await horizontalOverflow(page),
      "scrolls sideways at 320 px",
    ).toEqual({ overflow: 0, culprits: [] });
    expect(await axeViolations(page), "axe at 320 px").toEqual([]);

    await page.setViewportSize({ width: 640, height: 640 });
    expect(
      await horizontalOverflow(page),
      "scrolls sideways at 640 px",
    ).toEqual({ overflow: 0, culprits: [] });
  });
}
