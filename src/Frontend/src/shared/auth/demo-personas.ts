import type { CurrentUser, Permission, Role } from "@/shared/auth/types";

/**
 * The four synthetic demo personas (ADR-018 §4, infra/keycloak/carebridge-realm.json), as `/bff/user` would return
 * them. Used by Storybook ("shell renders for all personas") and the tests only (`sessionHandler(demoPersonas.cora)`,
 * src/shared/auth/testing). They are not a login: the app always reads the user from the BFF (#54).
 */

const permissionsByRole: Record<Role, readonly Permission[]> = {
  CareCoordinator: [
    "cases.read",
    "cases.write",
    "careplans.read",
    "careplans.write",
    "observations.read",
    "observations.record",
    "alerts.read",
    "alerts.triage",
    "coordination.read",
    "coordination.write",
    "coordination.assign",
    "notifications.inbox",
    "notifications.send",
    "insights.read",
  ],
  Clinician: [
    "cases.read",
    "careplans.read",
    "careplans.write",
    "observations.read",
    "observations.record",
    "alerts.read",
    "alerts.triage",
    "coordination.read",
    "notifications.inbox",
    "insights.read",
  ],
  OpsManager: [
    "cases.read",
    "careplans.read",
    "alerts.read",
    "coordination.read",
    "coordination.assign",
    "notifications.inbox",
    "notifications.send",
    "insights.read",
    "audit.read",
    "admin.config",
    "admin.demo-reset",
  ],
  Auditor: [
    "notifications.inbox",
    "audit.read",
    "audit.verify",
    "audit.export",
  ],
};

function persona(sub: string, name: string, role: Role): CurrentUser {
  return { sub, name, roles: [role], permissions: permissionsByRole[role] };
}

export const demoPersonas = {
  cora: persona("synthetic-persona-cora", "Cora", "CareCoordinator"),
  drLee: persona("synthetic-persona-dr-lee", "Dr. Lee", "Clinician"),
  omar: persona("synthetic-persona-omar", "Omar", "OpsManager"),
  ava: persona("synthetic-persona-ava", "Ava", "Auditor"),
} as const satisfies Record<string, CurrentUser>;

export type DemoPersona = keyof typeof demoPersonas;
