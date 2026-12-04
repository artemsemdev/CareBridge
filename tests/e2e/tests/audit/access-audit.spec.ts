import {
  auditRecord,
  patientRecordAccessed,
  userIdOf,
  waitForAccessRecord,
} from "../../support/audit.ts";
import { openCase } from "../../support/care-management.ts";
import { expect, test } from "../../support/fixtures.ts";
import { CaseDetailPage } from "../../support/pages/cases-page.ts";

// Access auditing (#85): the BFF records who read which patient case. Opening a case reads it, its plan, its lists and
// its timeline through the BFF; the BFF publishes one PatientRecordAccessed per user and case in a five-minute window,
// with the reader's user id, the case id, the route template and the purpose, and the audit context stores it. Ava,
// the auditor, finds it in the audit log by the case. Cora opens the case through the API, which is a write and not an
// access; Ava's own reads of the audit log are not accesses either.
//
// Not @smoke: it needs the saved sessions of the setup project, which `pnpm test:smoke` skips. It runs in the full
// suite (`pnpm test`, e2e-full.yml).
test.describe("access auditing", () => {
  test.use({ persona: "drLee" });

  test("a clinician opens a case and the auditor sees who read it, why and through which route", async ({
    page,
    axe,
    seedAs,
  }) => {
    const opened = await openCase(await seedAs("cora"));
    const detail = new CaseDetailPage(page, axe);

    await page.goto(`/cases/${opened.id}`);
    await detail.expectCase(opened.id, opened.patientRef, {
      templateCode: "heart-failure",
      status: "Active",
    });
    // The SPA re-reads the case; that is the same visit, not another access.
    await page.reload();
    await detail.expectStatus("Active");

    // Dr. Lee's user id, from the same saved session through an API client that accepts the loopback development
    // certificate (page.request does not unless E2E_IGNORE_HTTPS_ERRORS is set).
    const me = await (await seedAs("drLee")).api.get("/bff/user");
    expect(me.status()).toBe(200);
    const drLee = userIdOf(((await me.json()) as { sub: string }).sub);

    const ava = await seedAs("ava");
    const record = await waitForAccessRecord(ava, opened.id);

    expect(record).toMatchObject({
      eventType: patientRecordAccessed,
      source: "audit",
      subjectType: "case",
      subjectId: opened.id,
      caseId: opened.id,
      actorId: drLee,
    });

    // The record says through which route and why, never what was read: ids, the route template and a purpose code.
    const { payload } = await auditRecord(ava, record.id);
    expect(payload).toMatchObject({
      caseId: opened.id,
      accessedByUserId: drLee,
      purposeCode: "treatment",
    });
    expect(payload.routeKey).toMatch(/^\/api\/[a-z-]+\/v1\/\S*\{caseId\}/);
    expect(payload.routeKey).not.toContain(opened.id);
    const text = JSON.stringify(payload);
    expect(text).not.toContain(opened.patientRef);
    expect(text).not.toContain("Dr. Lee");
    expect(text).not.toContain("synthetic-persona");
  });
});
