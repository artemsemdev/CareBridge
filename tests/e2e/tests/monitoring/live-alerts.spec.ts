import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import {
  firstAppearance,
  recordFirstAppearance,
  waitForLiveConnection,
} from "../../support/live.ts";
import {
  abnormalReadings,
  recordReading,
  waitForAlerts,
} from "../../support/monitoring.ts";
import { AlertsPage } from "../../support/pages/alerts-page.ts";

// Real-time updates (#81, ADR-020): an alert raised while the queue is open appears without a reload, within 2 seconds
// of being raised, pushed from Monitoring's alert-raised through Service Bus, the BFF's subscription and its SignalR hub;
// the SPA re-reads the queue when the push arrives.
//
// How it is measured: the budget runs from the alert's `raisedAt` (the Monitoring API's clock, when the rules raised it;
// the event is published in the same transaction) to the moment its row is added to the page (the browser's clock,
// recorded by a MutationObserver, so it does not depend on how often the test polls). Both clocks are the same machine's
// when the global setup runs the AppHost (locally, CI). The whole flow, from the reading to the row, is bounded
// separately and more loosely, because the rules engine raises alerts asynchronously (ADR-014: 30 s at p95).
//
// While the live connection is up, the queue polls only every 5 minutes (a safety net), so a row within 2 seconds is
// the push, not a poll. Not @smoke: it needs the saved session of the setup project, like the other monitoring tests.

/** The acceptance criterion of #81. */
const liveBudgetMs = 2_000;

test.describe("live alerts", () => {
  test.use({ persona: "cora" });

  test("an alert raised while the queue is open appears without a reload within 2 seconds", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const alerts = new AlertsPage(page, axe);

    const live = waitForLiveConnection(page);
    await page.goto(`/alerts?caseId=${opened.id}`);
    await expect(
      alerts.main.getByRole("heading", { level: 1, name: "Alerts" }),
    ).toBeVisible();
    await expect(
      alerts.main.getByRole("heading", {
        name: "No alerts match these filters",
      }),
    ).toBeVisible();
    await live;
    await axe.check(page);

    // Marks the document: a page load would lose the mark, and the observer with it.
    await page.evaluate(() => {
      document.documentElement.dataset.e2eNoReload = "true";
    });
    await recordFirstAppearance(page, "main table tbody tr", "High heart rate");

    // Recorded through the API, as a device or another user would: this tab did not record it, so it also toasts.
    const recordedAt = Date.now();
    await recordReading(seed, opened.id, abnormalReadings.highHeartRate);

    await expect(alerts.row("High heart rate")).toBeVisible({
      timeout: 45_000,
    });
    const seenAt = await firstAppearance(page);
    const [alert] = await waitForAlerts(seed, opened.id, 1);
    expect(alert?.title).toBe("High heart rate");
    const raisedAt = Date.parse(alert?.raisedAt ?? "");
    expect(Number.isNaN(raisedAt)).toBe(false);

    const latency = seenAt - raisedAt;
    test.info().annotations.push({
      type: "live-latency",
      description: `${String(latency)} ms from raisedAt to the row; ${String(seenAt - recordedAt)} ms from the reading`,
    });
    expect(
      latency,
      "ms from the alert's raisedAt to its row",
    ).toBeLessThanOrEqual(liveBudgetMs);
    expect(seenAt - recordedAt, "ms from the reading to the row").toBeLessThan(
      45_000,
    );

    expect(
      await page.evaluate(() => document.documentElement.dataset.e2eNoReload),
    ).toBe("true");

    // A high-severity alert is toasted: the alert's own toast, or the notification to Cora about it, which shares its id.
    await alerts.expectToast(
      new RegExp(`High-severity alert raised|High alert on case ${opened.id}`),
    );
    await axe.check(page);
  });
});
