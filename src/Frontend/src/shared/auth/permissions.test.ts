import { describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { describeRoles, hasPermission } from "@/shared/auth/permissions";

describe("hasPermission", () => {
  it("is true only for a permission the user holds", () => {
    expect(hasPermission(demoPersonas.ava, "audit.read")).toBe(true);
    expect(hasPermission(demoPersonas.ava, "cases.read")).toBe(false);
  });

  it("is false for a signed-out visitor", () => {
    expect(hasPermission(null, "notifications.inbox")).toBe(false);
  });
});

describe("describeRoles", () => {
  it("names the roles for people", () => {
    expect(describeRoles(demoPersonas.omar)).toBe("Operations manager");
    expect(
      describeRoles({
        ...demoPersonas.cora,
        roles: ["CareCoordinator", "Auditor"],
      }),
    ).toBe("Care coordinator, Auditor");
  });
});
