import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { abnormalReadings, recordReading } from "../../support/monitoring.ts";
import { NotificationCenter } from "../../support/pages/notification-center.ts";

// The notification center through the whole system (#80, #82): a High alert notifies the care coordinator in the app
// (the default routing rules), the header's bell counts it, its panel and the inbox list it, and Cora marks it read.
// Other tests' alerts notify Cora too, so the test finds its notification by its case and never asserts a count.
//
// Not @smoke: it needs the saved session of the setup project.

test.describe("the notification center as a coordinator", () => {
  test.use({ persona: "cora" });

  test("an alert's notification shows under the bell and in the inbox, and Cora marks it read", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const center = new NotificationCenter(page, axe);

    await center.gotoInbox(true);
    await recordReading(seed, opened.id, abnormalReadings.highHeartRate);

    // The alert, then its notification, arrive asynchronously; the open inbox refreshes on the live push, without a
    // reload (reloading in a loop would spend the persona's share of the BFF's rate limit).
    const entry = center.entry(center.main, opened.id);
    await expect(entry).toHaveCount(1, { timeout: 60_000 });
    await expect(entry).toContainText(`High alert on case ${opened.id}`);

    // The bell counts it, and its panel lists the newest.
    await center.expectUnread();
    await center.openPanel();
    await expect(
      center.panel.getByRole("heading", { level: 2, name: "Notifications" }),
    ).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(center.panel).toBeHidden();

    // Marked read in the full inbox, it stays there, no longer highlighted, and leaves the unread view.
    await center.gotoInbox();
    await center.markRead(entry);
    await axe.check(page);
    await center.gotoInbox(true);
    await expect(entry).toHaveCount(0);
  });
});
