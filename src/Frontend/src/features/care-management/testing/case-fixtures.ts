// Test-only: synthetic Care Management data (ADR-010). Patient references are PT- and digits, diagnoses are
// ICD-10-CM shaped codes, ids are fixed UUIDs, so tests and stories are deterministic.
import type {
  CaseListItem,
  CaseResponse,
  CaseStatus,
  OpenCaseRequest,
} from "@/shared/api/generated/care-management";

/** A fixed, valid UUID for case `n` (1-based). */
export function caseId(n: number): string {
  return `019ae0d4-0000-7000-8000-${String(n).padStart(12, "0")}`;
}

/** A list item; `n` picks a distinct id, patient reference and discharge date (newer for lower `n`). */
export function buildCaseListItem(
  n: number,
  overrides: Partial<CaseListItem> = {},
): CaseListItem {
  const day = 28 - ((n - 1) % 28);
  const dischargeDate = `2026-11-${String(day).padStart(2, "0")}`;
  return {
    id: caseId(n),
    patientRef: `PT-${String(900_000 + n).padStart(6, "0")}`,
    primaryDiagnosis: ["I50.9", "J44.1", "E11.9", "N18.3"][n % 4] ?? "I50.9",
    dischargeDate,
    status: "active",
    statusChangedAt: `${dischargeDate}T12:00:00+00:00`,
    ...overrides,
  };
}

/** `count` list items, newest discharge first, as the API orders them. */
export function buildCaseList(
  count: number,
  status: (n: number) => CaseStatus = () => "active",
): CaseListItem[] {
  return Array.from({ length: count }, (_, index) =>
    buildCaseListItem(index + 1, { status: status(index + 1) }),
  );
}

/** A synthetic caseload with every status, for the default handlers, tests and stories. */
export const sampleCaseload: readonly CaseListItem[] = [
  buildCaseListItem(1, { status: "active" }),
  buildCaseListItem(2, { status: "onHold" }),
  buildCaseListItem(3, { status: "active" }),
  buildCaseListItem(4, { status: "readmitted" }),
  buildCaseListItem(5, { status: "closed" }),
  buildCaseListItem(6, { status: "open" }),
];

/** A case as `GET /v1/cases/{id}` and `POST /v1/cases` return it, with an active plan of the heart-failure template. */
export function buildCaseResponse(
  overrides: Partial<CaseResponse> = {},
): CaseResponse {
  const id = overrides.id ?? caseId(1);
  return {
    id,
    patientRef: "PT-900001",
    primaryDiagnosis: "I50.9",
    dischargeDate: "2026-11-28",
    status: "active",
    openedAt: "2026-11-29T09:15:00+00:00",
    statusChangedAt: "2026-11-29T09:15:00+00:00",
    holdReason: null,
    outcome: null,
    endedAt: null,
    carePlan: {
      id: "019ae0d4-0000-7000-9000-000000000001",
      templateCode: "heart-failure",
      templateVersion: 1,
      status: "active",
      activatedAt: "2026-11-29T09:15:00+00:00",
      endedAt: null,
      milestones: [
        {
          id: "019ae0d4-0000-7000-a000-000000000001",
          code: "follow-up-call-48h",
          title: "Follow-up phone call within 48 hours of discharge",
          kind: "phoneCall",
          dueDate: "2026-11-30",
          status: "pending",
        },
        {
          id: "019ae0d4-0000-7000-a000-000000000002",
          code: "cardiology-follow-up",
          title: "Cardiology or primary care follow-up appointment",
          kind: "appointment",
          dueDate: "2026-12-05",
          status: "pending",
        },
        {
          id: "019ae0d4-0000-7000-a000-000000000003",
          code: "daily-weight",
          title: "Daily weight log reviewed",
          kind: "selfMonitoring",
          dueDate: "2026-12-12",
          status: "pending",
        },
      ],
    },
    ...overrides,
  };
}

/** The case the API would open for an intake request: the request's values, normalized, with the default plan. */
export function caseOpenedFrom(
  request: OpenCaseRequest,
  id: string = caseId(99),
): CaseResponse {
  return buildCaseResponse({
    id,
    patientRef: request.patientRef ?? "",
    primaryDiagnosis: request.primaryDiagnosis ?? "",
    dischargeDate: request.dischargeDate ?? "",
  });
}
