import { describe, expect, it } from "vitest";
import { tourStepsFor } from "@/app/demo/tour-steps";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { visibleNavigation } from "@/shared/layout/navigation";

// The shell's other tour targets: the banner, the command palette button and the user menu show for every user.
const shellTargets = ["synthetic-banner", "command-palette", "user-menu"];

describe("tourStepsFor", () => {
  it.each(Object.entries(demoPersonas))(
    "gives %s five to seven steps, starting with a welcome",
    (_key, user) => {
      const steps = tourStepsFor(user);

      expect(steps.length).toBeGreaterThanOrEqual(5);
      expect(steps.length).toBeLessThanOrEqual(7);
      expect(steps[0]?.title).toBe(`Welcome, ${user.name}`);
      expect(steps[0]?.target).toBeUndefined();
      expect(new Set(steps.map((step) => step.id)).size).toBe(steps.length);
    },
  );

  it.each(Object.entries(demoPersonas))(
    "points %s only at what their shell shows",
    (_key, user) => {
      const shown = new Set([
        ...visibleNavigation(user).map((item) => `nav-${item.id}`),
        ...shellTargets,
      ]);

      for (const step of tourStepsFor(user)) {
        if (step.target !== undefined) {
          expect(shown).toContain(step.target);
        }
      }
    },
  );

  it("has no tour for a user without a known role", () => {
    expect(
      tourStepsFor({ ...demoPersonas.cora, roles: [], permissions: [] }),
    ).toEqual([]);
  });
});
