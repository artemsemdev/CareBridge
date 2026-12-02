import { describe, expect, it } from "vitest";
import { parseCurrentUser } from "@/shared/auth/current-user";
import { demoPersonas } from "@/shared/auth/demo-personas";

describe("parseCurrentUser", () => {
  it("accepts the /bff/user body of every persona as it is", () => {
    for (const persona of Object.values(demoPersonas)) {
      expect(parseCurrentUser(structuredClone(persona))).toEqual(persona);
    }
  });

  it("drops roles and permissions the SPA does not know yet, and keeps the rest", () => {
    expect(
      parseCurrentUser({
        sub: "synthetic-persona-omar",
        name: "Omar",
        roles: ["OpsManager", "PlatformAdmin"],
        permissions: ["audit.read", "reports.schedule"],
      }),
    ).toEqual({
      sub: "synthetic-persona-omar",
      name: "Omar",
      roles: ["OpsManager"],
      permissions: ["audit.read"],
    });
  });

  it("ignores members it does not use", () => {
    expect(
      parseCurrentUser({ ...demoPersonas.ava, email: "ava@example.test" }),
    ).toEqual(demoPersonas.ava);
  });

  // Typed as unknown: the bodies are not users, and a string among them would make `sub` look like String's.
  it.each<[string, unknown]>([
    ["no subject", { ...demoPersonas.cora, sub: "" }],
    ["no name", { sub: "s", roles: [], permissions: [] }],
    ["roles that are not a list", { ...demoPersonas.cora, roles: "Clinician" }],
    [
      "a permission that is not text",
      { ...demoPersonas.cora, permissions: [1] },
    ],
    ["not an object", "Cora"],
    ["nothing", null],
  ])("rejects a body with %s", (_case, body) => {
    expect(() => parseCurrentUser(body)).toThrow();
  });
});
