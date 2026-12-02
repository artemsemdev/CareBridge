/**
 * The signed-in user, shaped like the BFF's `/bff/user` response (ADR-018 §1): display claims and the permissions the
 * BFF derived from the user's roles. Never tokens. Fetching it is #54; until then the shell receives it as a prop.
 */
export interface CurrentUser {
  /** The subject (`sub` claim): the IdP's stable user ID. */
  sub: string;
  /** The display name (`name` claim). */
  name: string;
  /** The application roles (`roles` claim). */
  roles: readonly Role[];
  /** The permissions those roles grant (ADR-018 §4). The UI shows and hides features by permission, never by role. */
  permissions: readonly Permission[];
}

/** The application roles of ADR-018 §4, one per persona. */
export type Role = "CareCoordinator" | "Clinician" | "OpsManager" | "Auditor";

/** The permissions of the ADR-018 §4 matrix. The services enforce them; the UI only mirrors them. */
export type Permission =
  | "cases.read"
  | "cases.write"
  | "careplans.read"
  | "careplans.write"
  | "observations.read"
  | "observations.record"
  | "alerts.read"
  | "alerts.triage"
  | "coordination.read"
  | "coordination.write"
  | "coordination.assign"
  | "notifications.inbox"
  | "notifications.send"
  | "insights.read"
  | "audit.read"
  | "audit.verify"
  | "audit.export"
  | "admin.config"
  | "admin.demo-reset";
