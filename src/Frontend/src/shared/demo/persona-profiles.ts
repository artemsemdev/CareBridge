import type { Role } from "@/shared/auth/types";

/**
 * A demo persona's key, as the BFF's demo sign-in names it (`GET /bff/demo/personas`, src/Bff/CareBridge.Bff/Demo): the
 * Keycloak user name in kebab case.
 */
export type DemoPersonaKey = "cora" | "dr-lee" | "omar" | "ava";

/** What the landing page and the persona switcher say about a persona: who they are, what they do, what to try. */
export interface DemoPersonaProfile {
  key: DemoPersonaKey;
  name: string;
  role: Role;
  /** The role as the user menu shows it. */
  roleLabel: string;
  /** What the persona does, in a sentence. */
  summary: string;
  /** Two or three things to try first, each a short instruction. */
  tryThis: readonly string[];
}

/** The four synthetic personas of the realm (ADR-018 §4), in the order the landing page shows them. */
export const demoPersonaProfiles: readonly DemoPersonaProfile[] = [
  {
    key: "cora",
    name: "Cora",
    role: "CareCoordinator",
    roleLabel: "Care coordinator",
    summary:
      "Runs the caseload after discharge: takes patients in, keeps their care plans on track and works the follow-up queue.",
    tryThis: [
      "Take a patient in from Cases and watch the care plan activate.",
      "Record an abnormal reading on a case's Observations tab; the alert appears without a reload.",
      "Start and complete the follow-up task in Tasks.",
    ],
  },
  {
    key: "dr-lee",
    name: "Dr. Lee",
    role: "Clinician",
    roleLabel: "Clinician",
    summary:
      "Reviews the patients who need a clinician: triages alerts, reads vital-sign trends and adjusts care plans.",
    tryThis: [
      "Acknowledge and resolve an alert in Alerts.",
      "Open a case and read its vital-sign charts on the Observations tab.",
      "Check the care plan's milestones on the Care plan tab.",
    ],
  },
  {
    key: "omar",
    name: "Omar",
    role: "OpsManager",
    roleLabel: "Operations manager",
    summary:
      "Watches the whole operation: open alerts, task SLAs and workload on the dashboard, and who works on what.",
    tryThis: [
      "Read today's open alerts and SLA figures on the Insights dashboard.",
      "Assign unassigned tasks in the Tasks work queue.",
      "Look up who opened a case in the Audit log.",
    ],
  },
  {
    key: "ava",
    name: "Ava",
    role: "Auditor",
    roleLabel: "Auditor",
    summary:
      "Checks the record, without access to case data: the tamper-evident audit log, its hash chain and exports.",
    tryThis: [
      "See the audit chain verified at the top of the Audit log.",
      "Open an access record and read it in full.",
      "Export a case's audit trail as CSV.",
    ],
  },
];

/** The persona profiles for the keys the BFF offers, in the landing page's order; unknown keys are left out. */
export function profilesFor(
  keys: readonly string[],
): readonly DemoPersonaProfile[] {
  return demoPersonaProfiles.filter((profile) => keys.includes(profile.key));
}

/** The profile of the persona with this role, if it is a demo persona's. */
export function profileForRole(role: Role): DemoPersonaProfile | undefined {
  return demoPersonaProfiles.find((profile) => profile.role === role);
}
