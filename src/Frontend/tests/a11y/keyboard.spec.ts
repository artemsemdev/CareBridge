/// <reference lib="dom" />
import { expect, test } from "@playwright/test";
import type { Page } from "@playwright/test";
import { openStory } from "./stories.ts";

// Keyboard-only use with the real keyboard (Playwright's, not a simulated one), in the light and the dark theme
// (#94, docs/accessibility.md): WCAG 2.1.1 keyboard, 2.1.2 no keyboard trap, 2.4.1 bypass blocks, 2.4.3 focus order,
// 2.4.7 focus visible (with the 3:1 of 1.4.11 for the indicator: an opaque --ring), 2.4.11 focus not obscured, and
// focus management of dialogs, menus and popovers (Escape closes them and the focus returns to what opened them).

test.use({ reducedMotion: "reduce" });

/** What the focused element is and shows, once the styles of the new focus have applied. */
interface FocusReport {
  /** The element's tag or role and its accessible name (approximated: aria-label or text). */
  name: string;
  /** Set once the walk has seen the element (a `data-` attribute on it), so a second visit ends the walk. */
  visited: boolean;
  /** A missing or translucent indicator, or an obscured element; empty when all is well. */
  problems: string[];
}

/**
 * Inspects the focused element after two animation frames (a style that transitions, even for 0.01 ms, shows its
 * end value only then):
 *
 * - an indicator that is visible and opaque: an outline, or a box shadow ring (the design system's `ring-*`) of at
 *   least 1 px, in a colour without transparency. A text input inside an input group shows the ring on the group;
 * - not obscured: the element's centre is in the viewport and not covered by another element (a sticky header, a
 *   toast).
 */
async function inspectFocus(page: Page): Promise<FocusReport | null> {
  return page.evaluate(async () => {
    await new Promise((resolve) => {
      requestAnimationFrame(() => requestAnimationFrame(resolve));
    });
    const element = document.activeElement as HTMLElement | null;
    if (element === null || element === document.body) {
      return null;
    }
    const label =
      element.getAttribute("aria-label") ??
      element.textContent.replace(/\s+/g, " ").trim().slice(0, 40);
    const name = `${element.getAttribute("role") ?? element.tagName.toLowerCase()} "${label}"`;
    const visited = element.dataset.a11yVisited === "true";
    element.dataset.a11yVisited = "true";

    function alphaOf(color: string): number {
      // rgb(...) / rgba(...) / oklab(... / a) / oklch(... / a)
      const slash = /\/\s*([\d.]+)(%?)\s*\)$/.exec(color);
      if (slash !== null) {
        const value = Number(slash[1]);
        return slash[2] === "%" ? value / 100 : value;
      }
      const rgba = /^rgba\([^,]+,[^,]+,[^,]+,\s*([\d.]+)\)$/.exec(color);
      return rgba === null ? 1 : Number(rgba[1]);
    }
    /** "ok", a problem, or undefined when the element shows no indicator of its own. */
    function indicatorOf(target: Element): string | undefined {
      const style = getComputedStyle(target);
      if (
        style.outlineStyle !== "none" &&
        Number.parseFloat(style.outlineWidth) >= 1
      ) {
        return alphaOf(style.outlineColor) >= 0.99
          ? "ok"
          : `a translucent outline (${style.outlineColor})`;
      }
      // Each shadow: "<color> <x> <y> <blur> <spread>"; a ring has a spread.
      const rings = [
        ...style.boxShadow.matchAll(
          /((?:rgba?|oklab|oklch|color)\([^)]*\))\s+(-?[\d.]+)px\s+(-?[\d.]+)px\s+(-?[\d.]+)px\s+(-?[\d.]+)px/g,
        ),
      ].filter((ring) => Number(ring[5]) >= 1 && alphaOf(ring[1] ?? "") > 0);
      if (rings.length === 0) {
        return undefined;
      }
      return rings.some((ring) => alphaOf(ring[1] ?? "") >= 0.99)
        ? "ok"
        : `a translucent ring (${rings.map((ring) => ring[1]).join(", ")})`;
    }
    const problems: string[] = [];
    const group = element.closest("[data-slot=input-group]");
    const indicator =
      (group === null ? undefined : indicatorOf(group)) ??
      indicatorOf(element) ??
      "no focus indicator";
    if (indicator !== "ok") {
      problems.push(`${name}: ${indicator}`);
    }

    const rect = element.getBoundingClientRect();
    const x = rect.left + rect.width / 2;
    const y = rect.top + rect.height / 2;
    if (x < 0 || y < 0 || x >= innerWidth || y >= innerHeight) {
      problems.push(`${name}: outside the viewport`);
    } else {
      const top = document.elementFromPoint(x, y);
      if (top !== null && !element.contains(top) && !top.contains(element)) {
        problems.push(
          `${name}: covered by <${top.tagName.toLowerCase()} class="${top.className}">`,
        );
      }
    }
    return { name, visited, problems };
  });
}

for (const theme of ["light", "dark"] as const) {
  test.describe(`${theme} theme`, () => {
    // Every Tab stop of these stories (the shell and each screen's main parts) shows an opaque, unobscured focus
    // indicator, and Tab never gets stuck: it reaches every stop and leaves the story.
    const screens = [
      "shell-appshell--omar",
      "care-management-case-filters--all-filters",
      "care-management-case-table--caseload",
      "care-management-case-overview--active-case",
      "care-management-care-plan--milestones",
      "care-management-case-intake-form--required-fields",
      "monitoring-alert-queue-table--mixed-severities",
      "monitoring-record-observation-form--client-validation",
      "monitoring-vitals-chart--table-fallback",
      "coordination-work-queue-list--team-list",
      "coordination-work-queue-board--team-board",
      "coordination-appointments-propose-form--validation",
      "notifications-notification-center-panel--mixed",
      "insights-dashboard--overview",
      "insights-case-timeline--overview",
      "audit-audit-log--auditor",
      "pages-not-found-404--unknown-address",
      "pages-forbidden-403--audit-log-for-a-care-coordinator",
      "states-problem-details--server-problem",
    ];
    for (const id of screens) {
      test(`every Tab stop of ${id} shows its focus`, async ({ page }) => {
        await openStory(page, id, theme);
        const names: string[] = [];
        const problems: string[] = [];
        // A play function may leave the focus on the story's last element, from where Tab leaves the page first: the
        // walk starts at the first stop it reaches and ends when the focus comes back to one it has seen.
        for (let press = 0; press < 100; press += 1) {
          await page.keyboard.press("Tab");
          const report = await inspectFocus(page);
          if (report === null) {
            if (names.length > 0) {
              break;
            }
            continue;
          }
          if (report.visited) {
            break;
          }
          names.push(report.name);
          problems.push(...report.problems);
        }
        expect(names.length, "Tab stops").toBeGreaterThan(0);
        expect(problems).toEqual([]);
      });
    }

    test("the skip link comes first, shows itself and moves the focus to the main content", async ({
      page,
    }) => {
      await openStory(page, "shell-appshell--cora", theme);
      await page.keyboard.press("Tab");
      const skipLink = page.getByRole("link", { name: "Skip to content" });
      await expect(skipLink).toBeFocused();
      await expect(skipLink).toBeInViewport();
      expect((await inspectFocus(page))?.problems).toEqual([]);
      await page.keyboard.press("Enter");
      await expect(page.getByRole("main")).toBeFocused();
    });

    test("the shell's Tab order follows the reading order: skip link, navigation, header", async ({
      page,
    }) => {
      await openStory(page, "shell-appshell--ava", theme);
      const order: string[] = [];
      for (let stop = 0; stop < 8; stop += 1) {
        await page.keyboard.press("Tab");
        order.push((await inspectFocus(page))?.name ?? "(body)");
      }
      expect(order).toEqual([
        'a "Skip to content"',
        expect.stringMatching(/^a "CareBridge/),
        'a "Home"',
        expect.stringMatching(/^a "Inbox/),
        'a "Audit log"',
        'button "Toggle Sidebar"',
        expect.stringMatching(/^button "Go to/),
        expect.stringMatching(/^button ".*Ava/),
      ]);
    });

    test("the focus is never hidden under the sticky header (2.4.11)", async ({
      page,
    }) => {
      await page.setViewportSize({ width: 1280, height: 600 });
      await openStory(page, "shell-appshell--cora", theme);
      // A long page: forty buttons in the main content, then Shift+Tab back up from the last one.
      await page.evaluate(() => {
        const main = document.querySelector("main");
        for (let index = 1; index <= 40; index += 1) {
          const button = document.createElement("button");
          button.textContent = `Row ${String(index)}`;
          button.style.display = "block";
          button.style.margin = "24px 0";
          main?.append(button);
        }
      });
      await page.getByRole("button", { name: "Row 40" }).focus();
      const header = page.getByRole("banner");
      for (let index = 39; index >= 1; index -= 1) {
        await page.keyboard.press("Shift+Tab");
        const button = page.getByRole("button", {
          name: `Row ${String(index)}`,
          exact: true,
        });
        await expect(button).toBeFocused();
        const [buttonBox, headerBox] = await Promise.all([
          button.boundingBox(),
          header.boundingBox(),
        ]);
        expect(
          buttonBox?.y ?? 0,
          `Row ${String(index)} below the header`,
        ).toBeGreaterThanOrEqual(
          (headerBox?.y ?? 0) + (headerBox?.height ?? 0),
        );
      }
    });

    test("a dialog takes the focus, keeps it, closes on Escape and gives it back", async ({
      page,
    }) => {
      await openStory(page, "ui-dialog--confirmation", theme);
      const trigger = page.getByRole("button", { name: "Close case" });
      await trigger.focus();
      await page.keyboard.press("Enter");
      const dialog = page.getByRole("dialog", { name: "Close case CB-1042?" });
      await expect(dialog).toBeVisible();
      for (let stop = 0; stop < 6; stop += 1) {
        await page.keyboard.press("Tab");
        expect(
          await dialog.evaluate((element) =>
            element.contains(document.activeElement),
          ),
          "the focus stays in the dialog",
        ).toBe(true);
        expect((await inspectFocus(page))?.problems).toEqual([]);
      }
      await page.keyboard.press("Escape");
      await expect(dialog).toBeHidden();
      await expect(trigger).toBeFocused();
    });

    test("a dialog opened by a plain button (no DialogTrigger) gives the focus back to it", async ({
      page,
    }) => {
      await openStory(
        page,
        "care-management-case-status-actions--active",
        theme,
      );
      const opener = page.getByRole("button", { name: "Put on hold" });
      await opener.focus();
      await page.keyboard.press("Enter");
      const dialog = page.getByRole("dialog", { name: "Put case on hold" });
      await expect(dialog).toBeVisible();
      await page.keyboard.press("Escape");
      await expect(dialog).toBeHidden();
      await expect(opener).toBeFocused();
    });

    test("the user menu opens from the keyboard, shows the focused item and closes on Escape", async ({
      page,
    }) => {
      await openStory(page, "shell-appshell--cora", theme);
      const trigger = page.getByRole("button", { name: /Cora/ });
      await trigger.focus();
      await page.keyboard.press("Enter");
      const menu = page.getByRole("menu");
      await expect(menu).toBeVisible();
      // Opened from the keyboard, the menu focuses its first item; the next one is then an arrow key away.
      const items = menu.locator("[role^=menuitem]");
      await expect(items.first()).toBeFocused();
      await page.keyboard.press("ArrowDown");
      await expect(items.nth(1)).toBeFocused();
      expect((await inspectFocus(page))?.problems).toEqual([]);
      await page.keyboard.press("Escape");
      await expect(menu).toBeHidden();
      await expect(trigger).toBeFocused();
    });

    test("the command palette opens with Ctrl+K, marks the chosen option and gives the focus back on Escape", async ({
      page,
    }) => {
      await openStory(page, "shell-appshell--cora", theme);
      const opener = page.getByRole("button", { name: /Go to/ });
      await opener.focus();
      await page.keyboard.press("Control+k");
      const dialog = page.getByRole("dialog", { name: "Command palette" });
      await expect(dialog).toBeVisible();
      await expect(
        dialog.getByRole("combobox", { name: "Go to" }),
      ).toBeFocused();
      // The option is chosen with aria-selected, not the DOM focus (which stays in the box): its ring is the indicator.
      // cmdk chooses the first option on open; ArrowDown moves to the second. Both the state and the ring are waited
      // for (auto-retrying), since the style is read from the element cmdk marks, after React has re-rendered it.
      const options = dialog.getByRole("option");
      await expect(options.first()).toHaveAttribute("aria-selected", "true");
      await page.keyboard.press("ArrowDown");
      const selected = options.nth(1);
      await expect(selected).toHaveAttribute("aria-selected", "true");
      await expect(selected).toHaveAttribute("data-selected", "true");
      await expect(
        dialog.locator("[role=option][aria-selected=true]"),
      ).toHaveCount(1);
      await expect
        .poll(() =>
          selected.evaluate((option) => getComputedStyle(option).boxShadow),
        )
        .toMatch(/0px 0px 0px 2px/);
      await page.keyboard.press("Escape");
      await expect(dialog).toBeHidden();
      await expect(opener).toBeFocused();
    });

    test("the notification bell's panel opens from the keyboard and closes on Escape", async ({
      page,
    }) => {
      await openStory(
        page,
        "notifications-notification-center-bell--unread",
        theme,
      );
      const bell = page.getByRole("button", {
        name: /^Notifications, \d+ unread$/,
      });
      await bell.focus();
      await page.keyboard.press("Enter");
      const panel = page.getByRole("dialog", { name: "Notifications" });
      await expect(panel).toBeVisible();
      await page.keyboard.press("Tab");
      expect(
        await panel.evaluate((element) =>
          element.contains(document.activeElement),
        ),
      ).toBe(true);
      await page.keyboard.press("Escape");
      await expect(panel).toBeHidden();
      await expect(bell).toBeFocused();
    });

    test("a toast is announced: it is added to a polite live region", async ({
      page,
    }) => {
      await openStory(page, "ui-toast--notification", theme);
      const region = page.locator("section[aria-live=polite]");
      await expect(region).toHaveAttribute("aria-label", /Notifications/);
      await expect(region.getByText("Task completed")).toBeVisible();
    });
  });
}
