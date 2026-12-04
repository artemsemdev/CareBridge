import { openCase } from "../../support/care-management.ts";
import { environment } from "../../support/environment.ts";
import { expect, test } from "../../support/fixtures.ts";
import { waitForLiveConnection } from "../../support/live.ts";
import {
  abnormalReadings,
  recordReading,
  waitForAlerts,
} from "../../support/monitoring.ts";
import {
  DashboardPage,
  dashboardReadySelector,
} from "../../support/pages/dashboard-page.ts";

// The operations dashboard (#87) on the running system: Insights (#86) counts the events of every context, the BFF
// serves its API, and the SPA refreshes the figures when an alert or task push arrives (2 and 10 seconds after it, so
// that Insights has counted the change; src/Frontend/README.md, "Live updates"). Not @smoke: it needs the saved sessions
// of the setup project.

/** The acceptance criterion of #87: the dashboard loads in under 1.5 s at the 95th percentile, on demo data. */
const loadBudgetMs = 1_500;
// Without E2E_ENFORCE_PERF_BUDGET: the bound that still catches a broken dashboard on a busy CI runner.
const regressionBoundMs = 5_000;
/** Page loads measured; the first, with a cold browser cache, is reported apart and not counted. */
const measuredLoads = 20;

/** The nearest-rank percentile of the samples (`p` between 0 and 100). */
function percentile(samples: readonly number[], p: number): number {
  const sorted = [...samples].sort((a, b) => a - b);
  const rank = Math.max(1, Math.ceil((p / 100) * sorted.length));
  return sorted[rank - 1] ?? Number.NaN;
}

test.describe("the operations dashboard", () => {
  test.use({ persona: "cora" });

  test("reflects a new alert without a reload", async ({ page, seed, axe }) => {
    // The rules engine and Insights both work asynchronously: up to 60 s for the alert, 30 s for the figure.
    test.slow();
    const opened = await openCase(seed);
    const dashboard = new DashboardPage(page, axe);

    const live = waitForLiveConnection(page);
    await dashboard.goto();
    await live;
    const before = await dashboard.keyFigureValue("Open alerts");
    expect(before, "the open alerts before the reading").not.toBeNaN();

    // Marks the document: a page load would lose the mark.
    await page.evaluate(() => {
      document.documentElement.dataset.e2eNoReload = "true";
    });

    // Recorded through the API, as a device or another user would. The rules raise a High alert asynchronously
    // (ADR-014: 30 s at p95); Insights counts it from the alert-raised event, and the push refreshes the figures.
    await recordReading(seed, opened.id, abnormalReadings.highHeartRate);
    // First the alert itself, through the Monitoring API: a failure here is the rules engine's, not the dashboard's.
    const [alert] = await waitForAlerts(seed, opened.id, 1);
    expect(alert?.title).toBe("High heart rate");
    const raisedAt = Date.parse(alert?.raisedAt ?? "");

    // Then the figure: the alert's push refreshes it 2 and 10 s later (the poll, every 60 s while the connection is up,
    // is only a safety net). Other workers' tests raise and resolve alerts on the same system: the count only has to
    // grow past the one before this reading, which this test's own alert makes it do.
    await expect
      .poll(() => dashboard.keyFigureValue("Open alerts"), {
        message: "the open alerts on the dashboard",
        timeout: 30_000,
      })
      .toBeGreaterThan(before);
    test.info().annotations.push({
      type: "dashboard-refresh",
      description: `${String(Date.now() - raisedAt)} ms from the alert's raisedAt to a higher open-alert figure`,
    });

    expect(
      await page.evaluate(() => document.documentElement.dataset.e2eNoReload),
      "the page was not reloaded",
    ).toBe("true");
    await dashboard.expectLoaded();
  });

  test("loads in under 1.5 seconds at the 95th percentile", async ({
    page,
    axe,
  }) => {
    test.slow();
    const dashboard = new DashboardPage(page, axe);

    // In every document: the time, from the start of the navigation (`performance.now()`), at which the dashboard
    // first marks itself ready, every part answered. A MutationObserver reacts to the change itself, so the time does
    // not depend on how often the test polls.
    await page.addInitScript((selector) => {
      const record = () => {
        if (
          document.documentElement.dataset.e2eReadyAt === undefined &&
          document.querySelector(selector) !== null
        ) {
          document.documentElement.dataset.e2eReadyAt = String(
            performance.now(),
          );
        }
      };
      new MutationObserver(record).observe(document, {
        subtree: true,
        childList: true,
        attributeFilter: ["data-dashboard-ready"],
      });
    }, dashboardReadySelector);

    const loads: number[] = [];
    for (let load = 0; load <= measuredLoads; load += 1) {
      await page.goto("/insights");
      await expect(page.locator(dashboardReadySelector)).toBeAttached();
      const readyAt = await page.evaluate(
        () => document.documentElement.dataset.e2eReadyAt,
      );
      expect(readyAt, "the ready time was recorded").toBeDefined();
      loads.push(Math.round(Number(readyAt)));
    }
    // Every part answered with its figures or chart, not with a problem.
    await dashboard.expectLoaded();

    const [cold = Number.NaN, ...warm] = loads;
    const p50 = percentile(warm, 50);
    const p95 = percentile(warm, 95);
    test.info().annotations.push({
      type: "dashboard-load",
      description:
        `p50 ${String(p50)} ms, p95 ${String(p95)} ms over ${String(warm.length)} page loads ` +
        `(navigation start to every part answered); first load, cold cache: ${String(cold)} ms; ` +
        `all: ${warm.join(", ")}`,
    });
    // The product's budget holds on a quiet machine (E2E_ENFORCE_PERF_BUDGET, support/environment.ts); otherwise only
    // a gross regression fails, and the annotation above keeps the numbers.
    expect(p95, "the 95th percentile of the load time, in ms").toBeLessThan(
      environment.enforcePerfBudget ? loadBudgetMs : regressionBoundMs,
    );
  });
});
