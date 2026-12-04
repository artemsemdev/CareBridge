import {
  patientRecordAccessed,
  userIdOf,
  waitForAccessRecordBy,
  waitForCaseRecords,
} from "../../support/audit.ts";
import { openCase } from "../../support/care-management.ts";
import { waitForTasks } from "../../support/coordination.ts";
import { expect, test } from "../../support/fixtures.ts";
import { abnormalReadings, recordReading } from "../../support/monitoring.ts";
import { AuditLogPage } from "../../support/pages/audit-log-page.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";

// Journey 5 of #90: the auditor verifies the chain and exports the trail of a case that the whole system touched. Cora
// opens a case and records an abnormal reading (Care Management, Monitoring), the alert becomes a task (Coordination),
// and Dr. Lee reads the case in his browser (the BFF's access record of his read; Cora's reads through the API have one
// of their own). Every one of those events lands in the tamper-evident log (Audit, #84). Ava, the auditor, sees the
// chain verified, finds the case's records from every context, reads an access record, and exports the case's trail as
// CSV, in sequence order.
//
// audit/audit-explorer.spec.ts checks the explorer's screens on a case with two events; this journey checks the trail
// of a case that crossed every context. Other events of the case (its notifications, for one) keep arriving while the
// test runs, so it asserts that the trail holds what it waited for, never an exact count.
//
// Not @smoke: it waits for asynchronous work in five contexts and needs the setup project's saved sessions.

/** The CSV header of the export (contracts/openapi/audit.v1.json, `ExportAuditRecords`). */
const csvHeader =
  "sequence,recordId,eventId,eventType,eventVersion,source,occurredAt,recordedAt,subjectType,subjectId,caseId,actorId,traceId,payload,hashVersion,previousHash,hash";

/** One event of each kind the journey causes, from every context that writes to the case's trail. */
const trailEvents = [
  "carebridge.care-management.case-opened",
  "carebridge.care-management.care-plan-activated",
  "carebridge.monitoring.observation-recorded",
  "carebridge.monitoring.alert-raised",
  "carebridge.coordination.task-created",
  patientRecordAccessed,
] as const;

test.describe("journey 5: the auditor verifies the chain and exports the trail", () => {
  test.use({ persona: "ava" });

  test("Ava verifies the chain and exports the trail of a case that every context touched", async ({
    page,
    seed,
    seedAs,
    pageAs,
    axe,
  }) => {
    test.slow();
    const explorer = new AuditLogPage(page, axe);

    const opened =
      await test.step("Cora opens a case and records an abnormal reading; the alert becomes a task", async () => {
        const cora = await seedAs("cora");
        const created = await openCase(cora);
        await recordReading(cora, created.id, abnormalReadings.highHeartRate);
        await waitForTasks(cora, created.id, 1);
        return created;
      });

    await test.step("Dr. Lee reads the case in his browser", async () => {
      const drLee = await pageAs("drLee");
      await drLee.goto(`/cases/${opened.id}`);
      await new CaseDetailPage(drLee, axe).expectCase(
        opened.id,
        opened.patientRef,
        { templateCode: "heart-failure", status: "Active" },
      );
    });

    const records =
      await test.step("every context's event reaches the audit log, Dr. Lee's read included", async () => {
        const me = await (await seedAs("drLee")).api.get("/bff/user");
        expect(me.status()).toBe(200);
        const drLee = userIdOf(((await me.json()) as { sub: string }).sub);
        const access = await waitForAccessRecordBy(seed, opened.id, drLee);
        const all = await waitForCaseRecords(seed, opened.id, trailEvents);
        expect(all.map((record) => record.id)).toContain(access.id);
        return all;
      });

    await test.step("Ava sees the chain verified and the case's records from every context", async () => {
      await explorer.goto();
      await explorer.expectChainVerified();
      await explorer.filterByCase(opened.id);
      await expect
        .poll(() => explorer.rows().count())
        .toBeGreaterThanOrEqual(records.length);
      for (const eventType of trailEvents) {
        const shortName = eventType.slice(eventType.lastIndexOf(".") + 1);
        await expect(
          explorer.rows().filter({ hasText: shortName }).first(),
        ).toBeVisible();
      }
    });

    await test.step("Ava reads an access record in full", async () => {
      await explorer.openRecord("patient-record-accessed");
      await expect(explorer.sheet).toContainText(patientRecordAccessed);
      await expect(
        explorer.sheet.getByRole("region", { name: "Payload" }),
      ).toContainText(opened.id);
      await expect(
        explorer.sheet.getByRole("region", { name: "Hash chain" }),
      ).toContainText(/Hash[\s\S]*[0-9a-f]{64}/);
      await page.keyboard.press("Escape");
      await expect(explorer.sheet).toBeHidden();
    });

    await test.step("Ava exports the case's trail as CSV, in sequence order", async () => {
      const exported = await explorer.exportTrail();
      expect(exported.fileName).toBe(`audit-trail-${opened.id}.csv`);
      const [header, ...rows] = exported.text.trimEnd().split(/\r?\n/);
      expect(header).toBe(csvHeader);
      // The leading columns hold no comma: sequence, record id, event id, event type.
      const columns = rows.map((row) => row.split(","));
      const recordIds = new Set(columns.map((row) => row[1]));
      for (const record of records) {
        expect(recordIds, `record ${record.id} is in the export`).toContain(
          record.id,
        );
      }
      for (const row of rows) {
        expect(row).toContain(opened.id);
        // Each record carries its own SHA-256 hash, the last column.
        expect(row).toMatch(/,[0-9a-f]{64}$/);
      }
      for (const eventType of trailEvents) {
        expect(columns.some((row) => row[3] === eventType)).toBe(true);
      }
      const sequences = columns.map((row) => Number(row[0]));
      expect(sequences).toEqual([...sequences].sort((a, b) => a - b));
      await expect(page.getByText("Audit trail exported")).toBeVisible();
    });
  });
});
