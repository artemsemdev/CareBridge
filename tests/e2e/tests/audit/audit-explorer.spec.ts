import { waitForCaseRecords } from "../../support/audit.ts";
import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { AuditLogPage } from "../../support/pages/audit-log-page.ts";

// The audit explorer (#88) on the running system: Cora opens a case through the API, its events (case-opened,
// care-plan-activated) reach the tamper-evident log (#84), and Ava, the auditor, sees the chain verified, finds the case's
// records, reads one with its payload and hashes, and exports the case's audit trail as CSV (the acceptance criterion of
// #88). The export goes through the SPA's API client (the BFF requires X-CSRF on /api), into a file the browser saves.
//
// Not @smoke: it needs the saved sessions of the setup project, which `pnpm test:smoke` skips.

/** The CSV header of the export (contracts/openapi/audit.v1.json, `ExportAuditRecords`). */
const csvHeader =
  "sequence,recordId,eventId,eventType,eventVersion,source,occurredAt,recordedAt,subjectType,subjectId,caseId,actorId,traceId,payload,hashVersion,previousHash,hash";

const caseEvents = [
  "carebridge.care-management.case-opened",
  "carebridge.care-management.care-plan-activated",
];

test.describe("the audit explorer", () => {
  test.use({ persona: "ava" });

  test("the auditor sees the chain verified and exports a case's audit trail", async ({
    page,
    axe,
    seed,
    seedAs,
  }) => {
    const opened = await openCase(await seedAs("cora"));
    const records = await waitForCaseRecords(seed, opened.id, caseEvents);
    const explorer = new AuditLogPage(page, axe);

    await explorer.goto();
    await explorer.expectChainVerified();

    // The case's records, from the filter; the address keeps it.
    await explorer.filterByCase(opened.id);
    await expect(explorer.rows()).toHaveCount(records.length);
    await page.reload();
    await explorer.expectLoaded();
    await expect(explorer.rows()).toHaveCount(records.length);

    // One record in full: its payload as recorded, and its link in the chain.
    await explorer.openRecord("case-opened");
    await expect(explorer.sheet).toContainText(
      "carebridge.care-management.case-opened",
    );
    await expect(
      explorer.sheet.getByRole("region", { name: "Payload" }),
    ).toContainText(opened.id);
    const chain = explorer.sheet.getByRole("region", { name: "Hash chain" });
    await expect(chain).toContainText(/Hash[\s\S]*[0-9a-f]{64}/);
    await page.keyboard.press("Escape");
    await expect(explorer.sheet).toBeHidden();

    // The export: the case's records in sequence order, as CSV, named after the case.
    const exported = await explorer.exportTrail();
    expect(exported.fileName).toBe(`audit-trail-${opened.id}.csv`);
    const [header, ...rows] = exported.text.trimEnd().split(/\r?\n/);
    expect(header).toBe(csvHeader);
    expect(rows).toHaveLength(records.length);
    for (const row of rows) {
      expect(row).toContain(opened.id);
    }
    for (const eventType of caseEvents) {
      expect(rows.some((row) => row.includes(`,${eventType},`))).toBe(true);
    }
    const sequences = rows.map((row) => Number(row.split(",")[0]));
    expect(sequences).toEqual([...sequences].sort((a, b) => a - b));
    await expect(page.getByText("Audit trail exported")).toBeVisible();
  });
});
