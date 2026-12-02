import type { CurrentUser, Permission, Role } from "@/shared/auth/types";

/** True when the user holds the permission. No user (signed out) holds none. */
export function hasPermission(
  user: CurrentUser | null,
  permission: Permission,
): boolean {
  return user?.permissions.includes(permission) ?? false;
}

const roleLabels: Record<Role, string> = {
  CareCoordinator: "Care coordinator",
  Clinician: "Clinician",
  OpsManager: "Operations manager",
  Auditor: "Auditor",
};

/** The user's roles as display text ("Care coordinator"), for the user menu. */
export function describeRoles(user: CurrentUser): string {
  return user.roles.map((role) => roleLabels[role]).join(", ");
}
