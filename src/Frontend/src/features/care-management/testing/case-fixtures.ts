// Test-only: synthetic Care Management data (ADR-010). Patient references are PT- and digits, diagnoses are
// ICD-10-CM shaped codes, ids are fixed UUIDs, so tests and stories are deterministic.
import type {
  CarePlanProgress,
  CarePlanResponse,
  CarePlanSummary,
  CaseListItem,
  CaseResponse,
  CaseStatus,
  MilestoneResponse,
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
    // Opened at intake, the morning after the discharge.
    openedAt: `2026-11-${String(day + 1).padStart(2, "0")}T09:15:00+00:00`,
    statusChangedAt: `2026-11-${String(day + 1).padStart(2, "0")}T09:15:00+00:00`,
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

/** A fixed, valid UUID for milestone `n` (1-based), as in `buildCaseResponse`. */
export function milestoneId(n: number): string {
  return `019ae0d4-0000-7000-a000-${String(n).padStart(12, "0")}`;
}

/** A milestone as `GET /v1/cases/{id}/care-plan` returns it: pending, unless `overrides` say otherwise. */
export function buildMilestone(
  n: number,
  overrides: Partial<MilestoneResponse> = {},
): MilestoneResponse {
  return {
    id: milestoneId(n),
    code: `milestone-${String(n)}`,
    title: `Milestone ${String(n)}`,
    kind: "other",
    dueDate: "2026-12-05",
    status: "pending",
    becameDueAt: null,
    resolvedAt: null,
    completedBy: null,
    skipReason: null,
    ...overrides,
  };
}

/**
 * The active care plan of `buildCaseResponse()` as `GET /v1/cases/{id}/care-plan` returns it: the heart-failure
 * template's three pending milestones.
 */
export function buildCarePlan(
  overrides: Partial<CarePlanResponse> = {},
): CarePlanResponse {
  const milestones = overrides.milestones ?? [
    buildMilestone(1, {
      code: "follow-up-call-48h",
      title: "Follow-up phone call within 48 hours of discharge",
      kind: "phoneCall",
      dueDate: "2026-11-30",
    }),
    buildMilestone(2, {
      code: "cardiology-follow-up",
      title: "Cardiology or primary care follow-up appointment",
      kind: "appointment",
      dueDate: "2026-12-05",
    }),
    buildMilestone(3, {
      code: "daily-weight",
      title: "Daily weight log reviewed",
      kind: "selfMonitoring",
      dueDate: "2026-12-12",
    }),
  ];
  return {
    id: "019ae0d4-0000-7000-9000-000000000001",
    caseId: caseId(1),
    templateCode: "heart-failure",
    templateVersion: 1,
    status: "active",
    createdAt: "2026-11-29T09:15:00+00:00",
    activatedAt: "2026-11-29T09:15:00+00:00",
    endedAt: null,
    cancellationReason: null,
    progress: progressOf(milestones),
    ...overrides,
    milestones,
  };
}

/** The `progress` counts the API computes for these milestones. */
export function progressOf(
  milestones: readonly MilestoneResponse[],
): CarePlanProgress {
  const count = (status: MilestoneResponse["status"]) =>
    milestones.filter((milestone) => milestone.status === status).length;
  return {
    total: milestones.length,
    pending: count("pending"),
    due: count("due"),
    completed: count("completed"),
    skipped: count("skipped"),
    missed: count("missed"),
  };
}

/** The summary of a plan that a case carries (`CaseResponse.carePlan`). */
export function carePlanSummaryOf(plan: CarePlanResponse): CarePlanSummary {
  return {
    id: plan.id,
    templateCode: plan.templateCode,
    templateVersion: plan.templateVersion,
    status: plan.status,
    activatedAt: plan.activatedAt,
    endedAt: plan.endedAt,
    milestones: plan.milestones.map(
      ({ id, code, title, kind, dueDate, status }) => ({
        id,
        code,
        title,
        kind,
        dueDate,
        status,
      }),
    ),
  };
}

/** The "today" of `mixedCarePlan`, the stories and the tests that use it (a Thursday, UTC). */
export const fixtureToday = "2026-12-03";

/**
 * A heart-failure plan a week after discharge, on `fixtureToday`, with a milestone in every state: completed, missed,
 * skipped, overdue (due since 1 Dec), due (today) and upcoming. Three of six are resolved.
 */
export const mixedCarePlan: CarePlanResponse = buildCarePlan({
  milestones: [
    buildMilestone(1, {
      code: "follow-up-call-48h",
      title: "Follow-up phone call within 48 hours of discharge",
      kind: "phoneCall",
      dueDate: "2026-11-27",
      status: "completed",
      resolvedAt: "2026-11-26T15:20:00+00:00",
      completedBy: { kind: "manual", referenceId: null },
    }),
    buildMilestone(2, {
      code: "medication-reconciliation",
      title: "Medication reconciliation",
      kind: "medicationReview",
      dueDate: "2026-11-28",
      status: "missed",
      becameDueAt: "2026-11-28T00:00:00+00:00",
      resolvedAt: "2026-12-01T00:05:00+00:00",
    }),
    buildMilestone(3, {
      code: "education-session",
      title: "Heart-failure education session",
      kind: "education",
      dueDate: "2026-11-30",
      status: "skipped",
      resolvedAt: "2026-11-29T10:00:00+00:00",
      skipReason: "Attended the education class before discharge.",
    }),
    buildMilestone(4, {
      code: "cardiology-follow-up",
      title: "Cardiology or primary care follow-up appointment",
      kind: "appointment",
      dueDate: "2026-12-01",
      status: "due",
      becameDueAt: "2026-12-01T00:00:00+00:00",
    }),
    buildMilestone(5, {
      code: "daily-weight",
      title: "Daily weight log reviewed",
      kind: "selfMonitoring",
      dueDate: "2026-12-03",
      status: "due",
      becameDueAt: "2026-12-03T00:00:00+00:00",
    }),
    buildMilestone(6, {
      code: "thirty-day-review",
      title: "Thirty-day care review",
      kind: "other",
      dueDate: "2026-12-25",
    }),
  ],
});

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
