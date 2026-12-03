import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";
import { ObservationsTab } from "../../support/pages/observations-tab.ts";

// Recording a reading through the whole system (#74): the SPA reads the observation catalog and the case's readings
// from Monitoring through the BFF (/api/monitoring/...), records a reading with an Idempotency-Key, and shows it on the
// case's chart and in its table at once, highlighted when it falls in a threshold band, without a page load. The case
// is seeded through the Care Management API as Cora (support/care-management.ts); Monitoring has no copy of the
// caseload yet (#71), so it stores readings for any case id.
//
// Not @smoke: it needs the saved session of the setup project, which `pnpm test:smoke` skips. It runs in the full
// suite (`pnpm test`, e2e-full.yml).

/** A `datetime-local` value in UTC, `minutes` before now. */
function minutesAgo(minutes: number): string {
  return new Date(Date.now() - minutes * 60 * 1000).toISOString().slice(0, 16);
}

test.describe("the observations tab", () => {
  test.use({ persona: "cora" });

  test("a coordinator records an abnormal reading and sees it highlighted without a reload", async ({
    page,
    seed,
    axe,
  }) => {
    const opened = await openCase(seed);
    const detail = new CaseDetailPage(page, axe);
    const observations = new ObservationsTab(page, axe);

    await page.goto(`/cases/${opened.id}`);
    await detail.expectCase(opened.id, opened.patientRef, {
      templateCode: "heart-failure",
      status: "Active",
    });
    await detail.openTab("Observations");
    await observations.expectOpen(opened.id);
    await observations.expectNoReadings();

    // Marks the document: a page load would lose the mark.
    await page.evaluate(() => {
      document.documentElement.dataset.e2eNoReload = "true";
    });

    // A normal reading an hour ago, then a high one now.
    const normal = page.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        response.url().endsWith("/api/monitoring/v1/observations"),
    );
    await observations.record({
      type: "Heart rate",
      value: "72",
      takenAt: minutesAgo(60),
    });
    const normalResponse = await normal;
    expect(normalResponse.status()).toBe(201);
    expect(
      await normalResponse.request().headerValue("idempotency-key"),
    ).toMatch(/^[0-9a-f-]{36}$/);
    await observations.expectRecordedToast();
    await observations.expectFormCleared();
    await expect(observations.abnormalNotice()).toHaveCount(0);

    const abnormal = page.waitForResponse(
      (response) =>
        response.request().method() === "POST" &&
        response.url().endsWith("/api/monitoring/v1/observations"),
    );
    await observations.record({ type: "Heart rate", value: "135" });
    const abnormalResponse = await abnormal;
    expect(abnormalResponse.status()).toBe(201);
    expect(abnormalResponse.request().postDataJSON()).toMatchObject({
      caseId: opened.id,
      code: "8867-4",
      value: 135,
      unit: "/min",
      source: "manual",
    });
    // Each submission has its own key.
    expect(
      await abnormalResponse.request().headerValue("idempotency-key"),
    ).not.toBe(await normalResponse.request().headerValue("idempotency-key"));
    await observations.expectRecordedToast();

    // At once: the notice, the chart's summary and mark, and the table row, all saying "high".
    const notice = observations.abnormalNotice();
    await expect(notice).toContainText("Abnormal reading: high");
    await expect(notice).toContainText(
      /Heart rate 135 \/min on .* is above 120 \/min\./,
    );
    await expect(notice).toContainText("High heart rate");

    const title = "Heart rate (/min)";
    await expect(observations.chartImage(title)).toHaveAccessibleDescription(
      /^Latest: 135 \/min on .* \(high\)\. 2 readings in the last 7 days, from 72 to 135 \/min\. 1 abnormal: 1 high\.$/,
    );
    await expect(
      observations
        .chart(title)
        .locator('svg[role="img"] [data-severity="high"]'),
    ).toHaveCount(1);
    await expect(
      observations
        .chart(title)
        .locator('svg[role="img"] [data-severity="normal"]'),
    ).toHaveCount(1);
    await expect(
      observations
        .chart(title)
        .getByRole("list", { name: "Heart rate chart key" }),
    ).toContainText("High: above 120 /min or below 50 /min");

    const table = await observations.showTable("Heart rate", title);
    const highRow = observations.row(table, "135 /min");
    await expect(highRow).toHaveAttribute("data-severity", "high");
    await expect(highRow).toContainText("HighHigh heart rate");
    await expect(highRow).toContainText("Entered by hand");
    await expect(observations.row(table, "72 /min")).toContainText("Normal");

    // All of it without a page load.
    expect(
      await page.evaluate(() => document.documentElement.dataset.e2eNoReload),
    ).toBe("true");

    // The readings are stored: a reload reads them back, and the range survives it.
    await observations.chooseRange("48 hours");
    await page.reload();
    await observations.expectOpen(opened.id);
    await expect(page).toHaveURL(
      (url) => url.searchParams.get("range") === "48h",
    );
    await expect(observations.chartImage(title)).toHaveAccessibleDescription(
      /\(high\)\. 2 readings in the last 48 hours/,
    );
  });
});
