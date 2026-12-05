/// <reference lib="dom" />
import { readFileSync } from "node:fs";
import { expect } from "@playwright/test";
import type { Page } from "@playwright/test";

/** An entry of storybook-static/index.json, the story index that `storybook build` writes. */
export interface StoryEntry {
  id: string;
  title: string;
  name: string;
  type: "story" | "docs";
  tags?: string[];
}

const index = JSON.parse(
  readFileSync("storybook-static/index.json", "utf8"),
) as { entries: Record<string, StoryEntry> };

/** Every story of the static Storybook. */
export const stories = Object.values(index.entries).filter(
  (entry) => entry.type === "story",
);

export type Theme = "light" | "dark";

/**
 * Opens a story in its own frame (iframe.html) and waits until its render has ended: rendered, play function done.
 * Fails with the render phase if it errored or did not finish.
 */
export async function openStory(
  page: Page,
  id: string,
  theme: Theme = "light",
): Promise<void> {
  if (!stories.some((story) => story.id === id)) {
    throw new Error(`There is no story "${id}" in storybook-static.`);
  }
  await page.goto(
    `/iframe.html?id=${id}&viewMode=story&globals=theme:${theme}`,
  );
  const currentPhase =
    "(window.__STORYBOOK_PREVIEW__?.currentRender?.phase ?? 'not started')";
  const phase = await page
    .waitForFunction(
      `["finished", "errored", "aborted"].includes(${currentPhase}) && ${currentPhase}`,
      undefined,
      { timeout: 15_000 },
    )
    .then((handle) => handle.jsonValue())
    .catch(() => page.evaluate(currentPhase));
  expect(phase, `the render phase of ${id}`).toBe("finished");
  await page.evaluate(() => document.fonts.ready);
}

/** WCAG 2.2 level A and AA, as in the end-to-end tests (tests/e2e/support/axe.ts). */
const wcagTags = [
  "wcag2a",
  "wcag2aa",
  "wcag21a",
  "wcag21aa",
  "wcag22a",
  "wcag22aa",
];

const axeSource = readFileSync("node_modules/axe-core/axe.min.js", "utf8");

/** Runs axe (WCAG 2.2 A and AA) on the page and returns its violations as "rule: targets" lines. */
export async function axeViolations(page: Page): Promise<string[]> {
  await page.addScriptTag({ content: axeSource });
  return page.evaluate(async (tags) => {
    interface AxeResults {
      violations: {
        id: string;
        nodes: { target: string[] }[];
      }[];
    }
    const axe = (
      window as unknown as {
        axe: { run: (context: Node, options: unknown) => Promise<AxeResults> };
      }
    ).axe;
    const results = await axe.run(document, {
      runOnly: { type: "tag", values: tags },
    });
    return results.violations.map(
      (violation) =>
        `${violation.id}: ${violation.nodes.map((node) => node.target.join(" ")).join(", ")}`,
    );
  }, wcagTags);
}
