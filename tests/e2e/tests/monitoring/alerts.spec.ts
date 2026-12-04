import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import {
  abnormalReadings,
  recordReading,
  waitForAlerts,
} from "../../support/monitoring.ts";
import { AlertsPage } from "../../support/pages/alerts-page.ts";
import {
  CaseDetailPage,
  settleAnimations,
} from "../../support/pages/cases-page.ts";
import { ObservationsTab } from "../../support/pages/observations-tab.ts";

// Alerts through the whole system (#74, #75): a reading the rules grade abnormal raises an alert in Monitoring,
// asynchronously; the case page shows it without a reload, and the queue (/alerts) triages it through the BFF with
// the alert's ETag. Each test opens its own case and looks at the queue filtered to it, so the tests run in parallel
// with any other alerts in the system.
//
// Not @smoke: they need the saved sessions of the setup project, which `pnpm test:smoke` skips. They run in the full
// suite (`pnpm test`, e2e-full.yml).

test.describe("alerts as a coordinator", () => {
  test.use({ persona: "cora" });

  test("a reading's alert shows on the case without a reload, then is acknowledged and resolved in the queue", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const detail = new CaseDetailPage(page, axe);
    const observations = new ObservationsTab(page, axe);
    const alerts = new AlertsPage(page, axe);

    await page.goto(`/cases/${opened.id}`);
    await detail.expectCase(opened.id, opened.patientRef, {
      templateCode: "heart-failure",
      status: "Active",
    });
    await detail.openTab("Observations");
    await observations.expectOpen(opened.id);
    await observations.expectNoAlerts();

    // Marks the document: a page load would lose the mark.
    await page.evaluate(() => {
      document.documentElement.dataset.e2eNoReload = "true";
    });

    await observations.record({ type: "Heart rate", value: "135" });
    await observations.expectRecordedToast();

    // The rules raise the alert after the reading's request; the panel polls for it (ADR-014: 30 s at p95).
    const item = observations.alertItem("High heart rate");
    await expect(item).toBeVisible({ timeout: 45_000 });
    await expect(item).toContainText("Raised");
    expect(
      await page.evaluate(() => document.documentElement.dataset.e2eNoReload),
    ).toBe("true");
    await axe.check(page);

    // The queue, filtered to the case.
    await observations.openAlertQueue();
    await alerts.expectOpenForCase(opened.id);
    await alerts.expectTitles(["High heart rate"]);
    await alerts.expectStatus("High heart rate", "Open");

    await alerts.acknowledge("High heart rate");
    await alerts.resolve(
      "High heart rate",
      "Called the patient; a repeat reading was 78 /min.",
    );
    await expect(
      alerts.main.getByRole("heading", {
        name: "No alerts match these filters",
      }),
    ).toBeVisible();
    await axe.check(page);

    // Resolved alerts are one filter away.
    await alerts.main
      .getByRole("button", { name: "Resolved", exact: true })
      .click();
    await expect(page).toHaveURL((url) =>
      (url.searchParams.get("status") ?? "").includes("resolved"),
    );
    await alerts.expectStatus("High heart rate", "Resolved");
  });

  test("triages a case's alerts with the keyboard only", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    for (const reading of Object.values(abnormalReadings)) {
      await recordReading(seed, opened.id, reading);
    }
    await waitForAlerts(seed, opened.id, 3);
    const alerts = new AlertsPage(page, axe);

    await alerts.gotoCase(opened.id);
    // Triage order: the critical alert first, then the high ones.
    await expect(alerts.rows()).toHaveCount(3);
    await expect(alerts.rows().first()).toContainText(
      "Critical systolic blood pressure",
    );

    // j focuses the first row; a acknowledges it.
    await page.keyboard.press("j");
    await expect(alerts.focusedRow()).toContainText(
      "Critical systolic blood pressure",
    );
    await page.keyboard.press("a");
    await alerts.expectToast("Alert acknowledged");
    await alerts.expectStatus(
      "Critical systolic blood pressure",
      "Acknowledged",
    );

    // j, x selects the second; j, x the third; Shift+A acknowledges both in one batch.
    await page.keyboard.press("j");
    await page.keyboard.press("x");
    await page.keyboard.press("j");
    await page.keyboard.press("x");
    await expect(
      alerts.main.getByRole("region", { name: "Selected alerts" }),
    ).toContainText("2 alerts selected");
    await page.keyboard.press("Shift+A");
    await expect(
      alerts.main.getByRole("status").filter({ hasText: "2 acknowledged" }),
    ).toBeVisible();
    await alerts.expectStatus("High heart rate", "Acknowledged");
    await alerts.expectStatus("Low oxygen saturation", "Acknowledged");

    // r on the focused (third) row opens the resolve dialog on its note; Tab twice reaches Resolve alert.
    await expect(alerts.focusedRow()).toHaveCount(1);
    await page.keyboard.press("r");
    await alerts.fillResolveNote("Reviewed with the clinician by phone.");
    await page.keyboard.press("Tab");
    await page.keyboard.press("Tab");
    await expect(
      alerts.resolveDialog.getByRole("button", { name: "Resolve alert" }),
    ).toBeFocused();
    await page.keyboard.press("Enter");
    await expect(alerts.resolveDialog).toBeHidden();
    await alerts.expectToast("Alert resolved");
    await expect(alerts.rows()).toHaveCount(2);
    // The focus moves to the row that took the resolved one's place.
    await expect(alerts.focusedRow()).toHaveCount(1);

    // ? lists the shortcuts. The dialog fades and zooms in: axe measures its colors once it is at rest, as a key
    // caught mid-fade fails the colour-contrast rule (at rest it is well above 4.5:1 in both themes).
    await page.keyboard.press("?");
    const help = page.getByRole("dialog", { name: "Keyboard shortcuts" });
    await expect(help).toContainText("Acknowledge the selected alerts");
    await settleAnimations(page);
    await axe.check(page);
  });
});

test.describe("alerts as the operations manager", () => {
  test.use({ persona: "omar" });

  test("reads the queue without triage", async ({ page, axe }) => {
    // Omar may not open cases or record readings, so he reads the whole queue (other tests' alerts, or none) and no
    // alert offers him an action.
    const alerts = new AlertsPage(page, axe);

    await page.goto("/alerts");
    await expect(
      alerts.main.getByRole("heading", { level: 1, name: "Alerts" }),
    ).toBeVisible();
    // The queue has loaded: its table, or the empty state.
    await expect(
      alerts.table.or(
        alerts.main.getByRole("heading", { name: "No alerts to triage" }),
      ),
    ).toBeVisible();
    await expect(
      alerts.main.getByRole("button", { name: /^(Acknowledge|Resolve):/ }),
    ).toHaveCount(0);
    await expect(alerts.main.getByRole("checkbox")).toHaveCount(0);
    await axe.check(page);
  });
});
