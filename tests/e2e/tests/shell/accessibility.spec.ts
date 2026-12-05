import type { Page } from "@playwright/test";
import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { personas, screen, screenShown } from "../../support/personas.ts";

// WCAG 2.2 AA checks on the real screens, with real data through the BFF (#94, docs/accessibility.md). The SPA's
// own suite (src/Frontend/tests/a11y) runs the same kinds of checks on every story on every pull request; this one
// covers what only the whole app has: the page titles, the announcement of a navigation, the skip link in front of
// a real screen, every screen at 320 px (400 % zoom) and 640 px (200 % zoom), and every case tab a care
// coordinator sees (all but Audit) at 320 px, axe included.
//
// Not @smoke: it needs the saved sessions of the setup project. It runs in the full suite (`pnpm test`, e2e-full.yml).

/** How far the page scrolls sideways (WCAG 1.4.10: nothing but a data table may need it). */
function horizontalOverflow(page: Page): Promise<number> {
  return page.evaluate(
    "document.documentElement.scrollWidth - document.documentElement.clientWidth",
  );
}

test.describe("every screen of the operations manager's navigation", () => {
  // Omar's role grants every screen.
  const omar = personas.omar;
  test.use({ persona: "omar" });

  test("reflows at 320 and 640 px and is titled after itself", async ({
    page,
    shell,
  }) => {
    test.setTimeout(20_000 * (omar.navigation.length + 1));
    for (const label of omar.navigation) {
      await test.step(label, async () => {
        const shown = screenShown(screen(label), omar);
        await page.setViewportSize({ width: 320, height: 640 });
        await page.goto(screen(label).href);
        await shell.expectScreen(shown, omar);
        await expect(page).toHaveTitle(`${shown.label} · CareBridge`);
        expect(await horizontalOverflow(page), "at 320 px").toBe(0);
        await page.setViewportSize({ width: 640, height: 640 });
        expect(await horizontalOverflow(page), "at 640 px").toBe(0);
      });
    }
  });
});

test.describe("a case and its tabs", () => {
  test.use({ persona: "cora" });

  test("reflow at 320 px and pass the axe check", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    await page.setViewportSize({ width: 320, height: 640 });
    for (const tab of [
      "overview",
      "care-plan",
      "observations",
      "alerts",
      "tasks",
      "appointments",
      "timeline",
    ]) {
      await test.step(tab, async () => {
        await page.goto(`/cases/${opened.id}?tab=${tab}`);
        await expect(
          page
            .getByRole("tablist", { name: "Case sections" })
            .getByRole("tab", { selected: true }),
        ).toBeVisible();
        // Loaded: no skeleton left.
        await expect(page.locator("[data-slot=loading-skeleton]")).toHaveCount(
          0,
        );
        await expect(page).toHaveTitle("Case · Cases · CareBridge");
        await axe.check(page);
        expect(await horizontalOverflow(page), `${tab} at 320 px`).toBe(0);
      });
    }
  });
});

test.describe("keyboard and screen reader basics", () => {
  test.use({ persona: "cora" });

  test("the skip link, a navigation by keyboard, and its announcement", async ({
    page,
    shell,
  }) => {
    const cora = personas.cora;
    await page.goto("/cases");
    await shell.expectScreen(screen("Cases"), cora);
    await expect(page).toHaveTitle("Cases · CareBridge");

    await page.keyboard.press("Tab");
    await expect(
      page.getByRole("link", { name: "Skip to content" }),
    ).toBeFocused();
    await page.keyboard.press("Enter");
    await expect(shell.main).toBeFocused();

    const alerts = shell.navigation.getByRole("link", {
      name: /^Alerts( \(.+\))?$/,
    });
    await alerts.focus();
    await page.keyboard.press("Enter");
    await shell.expectScreen(screen("Alerts"), cora);
    await expect(page).toHaveTitle("Alerts · CareBridge");
    // The router loads no page, so the new title is announced in a polite live region.
    await expect(page.locator("[data-slot=route-announcer]")).toHaveText(
      "Alerts · CareBridge",
    );
  });
});
