import { createHash } from "node:crypto";
import { expect } from "@playwright/test";
import type { Seed } from "./seed.ts";

/** The event type of an access record (`Audit.Contracts.PatientRecordAccessed`, #85). */
export const patientRecordAccessed = "carebridge.audit.patient-record-accessed";

/**
 * The namespace of the name-based user ids (`SubjectUserIds.Namespace` in CareBridge.BuildingBlocks.Security). Never
 * changes: every published user id depends on it.
 */
const userIdNamespace = "7b1d6a3e-52c4-4f0e-9a43-3c2f6d0b8e15";

const guidPattern =
  /^[{(]?[0-9a-f]{8}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{4}-?[0-9a-f]{12}[)}]?$/i;

/**
 * The user id that integration events and audit records carry for a subject (`sub`), as `SubjectUserIds.FromSubject`
 * computes it: a GUID subject as it is, any other subject (the synthetic personas' `synthetic-persona-dr-lee`) the
 * UUIDv8 of SHA-256 over the namespace and the subject's UTF-8 bytes (RFC 9562, appendix B.2).
 */
export function userIdOf(subject: string): string {
  if (guidPattern.test(subject)) {
    const hex = subject.replace(/[^0-9a-f]/gi, "").toLowerCase();
    return formatUuid(Buffer.from(hex, "hex"));
  }
  const bytes = createHash("sha256")
    .update(Buffer.from(userIdNamespace.replaceAll("-", ""), "hex"))
    .update(subject, "utf8")
    .digest()
    .subarray(0, 16);
  bytes.writeUInt8((bytes.readUInt8(6) & 0x0f) | 0x80, 6); // version 8
  bytes.writeUInt8((bytes.readUInt8(8) & 0x3f) | 0x80, 8); // RFC 9562 variant
  return formatUuid(bytes);
}

function formatUuid(bytes: Buffer): string {
  const hex = bytes.toString("hex");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

/** What a test reads of an audit record (`AuditRecordSummary` in contracts/openapi/audit.v1.json). */
export interface AuditRecordSummary {
  id: string;
  eventType: string;
  source: string;
  subjectType: string;
  subjectId: string | null;
  caseId: string | null;
  actorId: string | null;
}

/** What a test reads of one audit record with its payload (`AuditRecordResponse`). */
export interface AuditRecordDetail extends AuditRecordSummary {
  payload: Record<string, unknown>;
}

/**
 * Waits until the audit log holds an access record of the case (`GET /api/audit/v1/audit-records?caseId=`,
 * `audit.read`): the BFF publishes it after the read and the audit context stores it asynchronously. Expects exactly
 * one, as one user's visit within the BFF's window gives, and returns it.
 */
export async function waitForAccessRecord(
  seed: Seed,
  caseId: string,
): Promise<AuditRecordSummary> {
  let records: AuditRecordSummary[] = [];
  await expect
    .poll(
      async () => {
        const response = await seed.api.get(
          `/api/audit/v1/audit-records?caseId=${caseId}&eventType=${patientRecordAccessed}`,
        );
        expect(response.status(), await response.text()).toBe(200);
        records = ((await response.json()) as { items: AuditRecordSummary[] })
          .items;
        return records.length;
      },
      { timeout: 60_000, intervals: [1_000] },
    )
    .toBeGreaterThan(0);
  const [record, ...others] = records;
  if (record === undefined || others.length > 0) {
    throw new Error(
      `Expected one access record of case ${caseId}, found ${String(records.length)}.`,
    );
  }
  return record;
}

/**
 * Waits until the audit log holds an access record of the case by this user (`actorId`, see `userIdOf`): a case that
 * several people read has one access record per reader. Returns it.
 */
export async function waitForAccessRecordBy(
  seed: Seed,
  caseId: string,
  actorId: string,
): Promise<AuditRecordSummary> {
  let records: AuditRecordSummary[] = [];
  await expect
    .poll(
      async () => {
        const response = await seed.api.get(
          `/api/audit/v1/audit-records?caseId=${caseId}&eventType=${patientRecordAccessed}`,
        );
        expect(response.status(), await response.text()).toBe(200);
        records = (
          (await response.json()) as { items: AuditRecordSummary[] }
        ).items.filter((item) => item.actorId === actorId);
        return records.length;
      },
      {
        message: `an access record of case ${caseId} by ${actorId}`,
        timeout: 60_000,
        intervals: [1_000],
      },
    )
    .toBeGreaterThan(0);
  const [record] = records;
  if (record === undefined) {
    throw new Error(`No access record of case ${caseId} by ${actorId}.`);
  }
  return record;
}

/**
 * Waits until the audit log holds a record of each of these event types for the case (`GET
 * /api/audit/v1/audit-records?caseId=`, `audit.read`): the audit context records the contexts' events asynchronously.
 * Returns the case's records, newest first.
 */
export async function waitForCaseRecords(
  seed: Seed,
  caseId: string,
  eventTypes: readonly string[],
): Promise<AuditRecordSummary[]> {
  let records: AuditRecordSummary[] = [];
  await expect
    .poll(
      async () => {
        const response = await seed.api.get(
          `/api/audit/v1/audit-records?caseId=${caseId}&pageSize=100`,
        );
        expect(response.status(), await response.text()).toBe(200);
        records = ((await response.json()) as { items: AuditRecordSummary[] })
          .items;
        return eventTypes.filter(
          (type) => !records.some((record) => record.eventType === type),
        );
      },
      { timeout: 60_000, intervals: [1_000] },
    )
    .toEqual([]);
  return records;
}

/** Reads one audit record with its payload (`GET /api/audit/v1/audit-records/{id}`). */
export async function auditRecord(
  seed: Seed,
  id: string,
): Promise<AuditRecordDetail> {
  const response = await seed.api.get(`/api/audit/v1/audit-records/${id}`);
  expect(response.status(), await response.text()).toBe(200);
  return (await response.json()) as AuditRecordDetail;
}
