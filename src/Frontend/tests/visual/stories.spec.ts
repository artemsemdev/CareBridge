import { readFileSync } from "node:fs";
import { expect, test } from "@playwright/test";

/** An entry of storybook-static/index.json, the story index that `storybook build` writes. */
interface IndexEntry {
  id: string;
  title: string;
  name: string;
  type: "story" | "docs";
  tags?: string[];
}

const index = JSON.parse(
  readFileSync("storybook-static/index.json", "utf8"),
) as { entries: Record<string, IndexEntry> };

// Only the stories tagged "visual" get a baseline: the shared components' overview stories and the shell per persona.
// The set stays small on purpose: every story here is a baseline to review whenever the design changes.
const stories = Object.values(index.entries).filter(
  (entry) => entry.type === "story" && entry.tags?.includes("visual") === true,
);

test("the Storybook build has stories tagged visual", () => {
  expect(stories.length).toBeGreaterThan(0);
});

for (const theme of ["light", "dark"] as const) {
  test.describe(`${theme} theme`, () => {
    for (const story of stories) {
      test(`${story.title}: ${story.name}`, async ({ page }) => {
        await page.goto(
          `/iframe.html?id=${story.id}&viewMode=story&globals=theme:${theme}`,
        );
        // Wait until the story's render has ended: rendered, play function (if any) and afterEach hooks done. Storybook
        // reports it as the render phase; "errored" or "aborted" fail the test with the phase in the message.
        const currentPhase =
          "(window.__STORYBOOK_PREVIEW__?.currentRender?.phase ?? 'not started')";
        const phase = await page
          .waitForFunction(
            `["finished", "errored", "aborted"].includes(${currentPhase}) && ${currentPhase}`,
            undefined,
            { timeout: 15_000 },
          )
          .then((handle) => handle.jsonValue())
          // On a timeout, report the phase the render was stuck in.
          .catch(() => page.evaluate(currentPhase));
        expect(phase, "the story's render phase").toBe("finished");
        await page.evaluate("document.fonts.ready");
        const html = expect(page.locator("html"));
        await (theme === "dark" ? html : html.not).toHaveClass(/\bdark\b/);
        await expect(page.locator("#storybook-root")).toHaveScreenshot(
          `${story.id}--${theme}.png`,
        );
      });
    }
  });
}
