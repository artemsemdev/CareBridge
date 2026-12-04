// Test-only: a synthetic audit log for the explorer's tests and stories (#88). Every id, hash and payload is made up;
// payloads carry ids and codes only, as the PHI-minimized events do. The hashes are fixed strings, not computed: the
// screen shows them, it does not check them (the API's verifier does).
import type {
  AuditRecordResponse,
  AuditRecordSummary,
  VerifyAuditChainResponse,
} from "@/shared/api/generated/audit";

/** The instant the audit fixtures are written against. */
export const auditFixtureNow = "2026-12-04T09:30:00.000Z";

/** The case most of the fixtures' records belong to, and a second one. */
export const auditCaseId = "019ae0d4-0000-7000-8000-000000000001";
export const otherAuditCaseId = "019ae0d4-0000-7000-8000-000000000002";

/** Cora's user id as events carry it (synthetic), and Dr. Lee's. */
export const coraUserId = "5c0a3f4e-1b2d-8e6f-9a7b-0c1d2e3f4a5b";
export const drLeeUserId = "6d1b4a5f-2c3e-8f7a-8b8c-1d2e3f4a5b6c";

function hex(n: number, length = 64): string {
  return n.toString(16).padStart(length, "0");
}

function recordId(sequence: number): string {
  return `019ae0d4-a0d1-7000-8000-${String(sequence).padStart(12, "0")}`;
}

interface RecordSpec {
  sequence: number;
  eventType: string;
  occurredAt: string;
  subjectType: string;
  subjectId: string;
  caseId: string | null;
  actorId: string | null;
  payload: Record<string, unknown>;
}

/** A full record: the spec, its ids, the trace and the chain fields. */
export function auditRecord(spec: RecordSpec): AuditRecordResponse {
  const [, source = "unknown"] = spec.eventType.split(".");
  return {
    id: recordId(spec.sequence),
    sequence: spec.sequence,
    eventId: `019ae0d4-e7e0-7000-8000-${String(spec.sequence).padStart(12, "0")}`,
    eventType: spec.eventType,
    eventVersion: 1,
    source,
    occurredAt: spec.occurredAt,
    recordedAt: new Date(Date.parse(spec.occurredAt) + 120).toISOString(),
    subjectType: spec.subjectType,
    subjectId: spec.subjectId,
    caseId: spec.caseId,
    actorId: spec.actorId,
    traceId: hex(spec.sequence * 7919, 32),
    payload: spec.payload,
    hashVersion: 1,
    previousHash: hex(spec.sequence === 1 ? 0 : (spec.sequence - 1) * 104729),
    hash: hex(spec.sequence * 104729),
  };
}

/** The summary of a record, as the list returns it: without the payload and the hashes. */
export function summaryOf(record: AuditRecordResponse): AuditRecordSummary {
  return {
    id: record.id,
    sequence: record.sequence,
    eventId: record.eventId,
    eventType: record.eventType,
    eventVersion: record.eventVersion,
    source: record.source,
    occurredAt: record.occurredAt,
    recordedAt: record.recordedAt,
    subjectType: record.subjectType,
    subjectId: record.subjectId,
    caseId: record.caseId,
    actorId: record.actorId,
    traceId: record.traceId,
  };
}

const alertId = "019ae0d4-71e7-7000-8000-000000000001";
const taskId = "019ae0d4-7a5c-7000-8000-000000000001";

/** A short log in sequence order: a case opened by Cora, an alert and its task, a read by Dr. Lee, another case. */
export const sampleAuditRecords: AuditRecordResponse[] = [
  auditRecord({
    sequence: 1,
    eventType: "carebridge.care-management.case-opened",
    occurredAt: "2026-12-01T10:00:00.000000Z",
    subjectType: "case",
    subjectId: auditCaseId,
    caseId: auditCaseId,
    actorId: coraUserId,
    payload: {
      caseId: auditCaseId,
      templateCode: "heart-failure",
      openedByUserId: coraUserId,
    },
  }),
  auditRecord({
    sequence: 2,
    eventType: "carebridge.monitoring.alert-raised",
    occurredAt: "2026-12-04T08:01:05.104211Z",
    subjectType: "alert",
    subjectId: alertId,
    caseId: auditCaseId,
    actorId: null,
    payload: {
      alertId,
      alertType: "threshold",
      caseId: auditCaseId,
      ruleCode: "threshold.systolic-blood-pressure",
      severity: "critical",
    },
  }),
  auditRecord({
    sequence: 3,
    eventType: "carebridge.coordination.task-created",
    occurredAt: "2026-12-04T08:01:06.004512Z",
    subjectType: "task",
    subjectId: taskId,
    caseId: auditCaseId,
    actorId: null,
    payload: { taskId, caseId: auditCaseId, type: "alert-follow-up" },
  }),
  auditRecord({
    sequence: 4,
    eventType: "carebridge.audit.patient-record-accessed",
    occurredAt: "2026-12-04T09:12:44.250000Z",
    subjectType: "case",
    subjectId: auditCaseId,
    caseId: auditCaseId,
    actorId: drLeeUserId,
    payload: {
      caseId: auditCaseId,
      accessedByUserId: drLeeUserId,
      routeKey: "/api/care-management/v1/cases/{caseId}",
      purposeCode: "treatment",
    },
  }),
  auditRecord({
    sequence: 5,
    eventType: "carebridge.care-management.case-opened",
    occurredAt: "2026-12-04T09:20:00.000000Z",
    subjectType: "case",
    subjectId: otherAuditCaseId,
    caseId: otherAuditCaseId,
    actorId: coraUserId,
    payload: {
      caseId: otherAuditCaseId,
      templateCode: "copd",
      openedByUserId: coraUserId,
    },
  }),
];

/** `count` records of one case in sequence order, a minute apart, ending at the fixtures' instant. */
export function buildAuditRecords(
  count: number,
  caseId = auditCaseId,
): AuditRecordResponse[] {
  return Array.from({ length: count }, (_, index) =>
    auditRecord({
      sequence: index + 1,
      eventType: "carebridge.monitoring.observation-recorded",
      occurredAt: new Date(
        Date.parse(auditFixtureNow) - (count - index) * 60_000,
      ).toISOString(),
      subjectType: "observation",
      subjectId: `019ae0d4-0b5e-7000-8000-${String(index + 1).padStart(12, "0")}`,
      caseId,
      actorId: coraUserId,
      payload: { caseId, code: "8867-4", source: "manual" },
    }),
  );
}

/** The verifier's answer for an intact log of these records. */
export function intactChain(
  records: readonly AuditRecordResponse[] = sampleAuditRecords,
  verifiedAt = auditFixtureNow,
): VerifyAuditChainResponse {
  const last = records.at(-1);
  return {
    status: "intact",
    recordCount: records.length,
    lastSequence: last?.sequence ?? 0,
    lastHash: last?.hash ?? hex(0),
    brokenAt: null,
    verifiedAt,
  };
}

/** The verifier's answer when record 3 was changed in place: records 1 and 2 verified. */
export const brokenChain: VerifyAuditChainResponse = {
  status: "broken",
  recordCount: 2,
  lastSequence: 2,
  lastHash: hex(2 * 104729),
  brokenAt: {
    sequence: 3,
    reason: "hashMismatch",
    explanation:
      "Record 3's stored fields hash to a different value than its stored hash.",
  },
  verifiedAt: auditFixtureNow,
};
