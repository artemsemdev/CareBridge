import { describe, expect, it } from "vitest";
import {
  auditSearchSchema,
  hasAuditFilters,
  toAuditRecordFilters,
} from "@/features/audit/explorer/audit-search";

const caseId = "019ae0d4-0000-7000-8000-000000000001";

describe("auditSearchSchema", () => {
  it("keeps valid filters, ids lower-cased", () => {
    expect(
      auditSearchSchema.parse({
        caseId: caseId.toUpperCase(),
        actorId: "5c0a3f4e-1b2d-8e6f-9a7b-0c1d2e3f4a5b",
        eventType: "carebridge.monitoring.alert-raised",
        from: "2026-12-01",
        to: "2026-12-04",
        record: "019ae0d4-a0d1-7000-8000-000000000003",
      }),
    ).toEqual({
      caseId,
      actorId: "5c0a3f4e-1b2d-8e6f-9a7b-0c1d2e3f4a5b",
      eventType: "carebridge.monitoring.alert-raised",
      from: "2026-12-01",
      to: "2026-12-04",
      record: "019ae0d4-a0d1-7000-8000-000000000003",
    });
  });

  it.each([
    { caseId: "PT-0001" },
    { actorId: 42 },
    { eventType: "carebridge.billing.invoice-sent" },
    { from: "yesterday" },
    { to: "2026-13-45" },
    { record: "1" },
  ])("drops the invalid filter %j", (search) => {
    // toEqual takes a property that is undefined for a missing one.
    expect(auditSearchSchema.parse(search)).toEqual({});
  });
});

describe("toAuditRecordFilters", () => {
  it("turns the days into the first and last microsecond of the UTC days", () => {
    expect(
      toAuditRecordFilters(
        auditSearchSchema.parse({
          caseId,
          eventType: "carebridge.audit.patient-record-accessed",
          from: "2026-12-01",
          to: "2026-12-04",
          record: "019ae0d4-a0d1-7000-8000-000000000003",
        }),
      ),
    ).toEqual({
      caseId,
      eventType: "carebridge.audit.patient-record-accessed",
      from: "2026-12-01T00:00:00Z",
      to: "2026-12-04T23:59:59.999999Z",
    });
  });

  it("leaves out what is not set, and the open record is not a filter", () => {
    const search = auditSearchSchema.parse({
      record: "019ae0d4-a0d1-7000-8000-000000000003",
    });

    expect(toAuditRecordFilters(search)).toEqual({});
    expect(hasAuditFilters(search)).toBe(false);
    expect(
      hasAuditFilters(
        auditSearchSchema.parse({
          actorId: "5c0a3f4e-1b2d-8e6f-9a7b-0c1d2e3f4a5b",
        }),
      ),
    ).toBe(true);
  });
});
