import * as z from "zod/mini";
import type { CurrentUser, Permission, Role } from "@/shared/auth/types";

// Every role and permission the SPA knows, as records so that the compiler checks the lists are complete: adding a
// member to `Role` or `Permission` (types.ts) without adding it here fails `pnpm typecheck`.
const knownRoles: Readonly<Record<Role, true>> = {
  CareCoordinator: true,
  Clinician: true,
  OpsManager: true,
  Auditor: true,
};

const knownPermissions: Readonly<Record<Permission, true>> = {
  "cases.read": true,
  "cases.write": true,
  "careplans.read": true,
  "careplans.write": true,
  "observations.read": true,
  "observations.record": true,
  "alerts.read": true,
  "alerts.triage": true,
  "coordination.read": true,
  "coordination.write": true,
  "coordination.assign": true,
  "notifications.inbox": true,
  "notifications.send": true,
  "insights.read": true,
  "audit.read": true,
  "audit.verify": true,
  "audit.export": true,
  "admin.config": true,
  "admin.demo-reset": true,
};

function isRole(value: string): value is Role {
  return Object.hasOwn(knownRoles, value);
}

function isPermission(value: string): value is Permission {
  return Object.hasOwn(knownPermissions, value);
}

/**
 * The body of `GET /bff/user` (`{ sub, name, roles, permissions }`, src/Bff/CareBridge.Bff/README.md). It is not in
 * a context's OpenAPI document, so it is checked here at run time instead of trusted.
 *
 * Roles and permissions the SPA does not know yet are dropped rather than rejected: the BFF may grant a permission
 * before the SPA ships the screen that uses it, and an unknown entry must never break the sign-in. Dropping one only
 * hides something; the services enforce every permission themselves (ADR-018 §3).
 */
const currentUserSchema = z.object({
  sub: z.string().check(z.minLength(1)),
  name: z.string(),
  roles: z.pipe(
    z.array(z.string()),
    z.transform((roles: string[]) => roles.filter(isRole)),
  ),
  permissions: z.pipe(
    z.array(z.string()),
    z.transform((permissions: string[]) => permissions.filter(isPermission)),
  ),
});

/** Checks a `/bff/user` body and returns the user, or throws a `ZodError` that names what is wrong. */
export function parseCurrentUser(body: unknown): CurrentUser {
  return currentUserSchema.parse(body);
}
