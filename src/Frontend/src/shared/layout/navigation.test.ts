/// <reference types="node" />
import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import {
  activeNavItem,
  groupNavigation,
  landingByRole,
  landingNavItem,
  navigation,
  visibleNavigation,
} from "@/shared/layout/navigation";
import { repoPath } from "@/test/repo-path";

const labelsFor = (user: CurrentUser | null) =>
  visibleNavigation(user).map((item) => item.label);

const careTeamScreens = [
  "Home",
  "Inbox",
  "Cases",
  "Alerts",
  "Tasks",
  "Appointments",
  "Insights",
];

describe("visibleNavigation", () => {
  it("shows each persona the screens its permissions allow (ADR-018 §4)", () => {
    expect(labelsFor(demoPersonas.cora)).toEqual(careTeamScreens);
    expect(labelsFor(demoPersonas.drLee)).toEqual(careTeamScreens);
    expect(labelsFor(demoPersonas.omar)).toEqual(
      navigation.map((item) => item.label),
    );
    expect(labelsFor(demoPersonas.ava)).toEqual(["Home", "Inbox", "Audit log"]);
  });

  it("shows nothing to a signed-out visitor", () => {
    expect(labelsFor(null)).toEqual([]);
  });

  it("has unique ids and links", () => {
    expect(new Set(navigation.map((item) => item.id)).size).toBe(
      navigation.length,
    );
    expect(new Set(navigation.map((item) => item.href)).size).toBe(
      navigation.length,
    );
  });
});

describe("landingNavItem", () => {
  it("lands the operations manager on the dashboard and every other persona on Home (#87)", () => {
    expect(landingNavItem(demoPersonas.omar)?.href).toBe("/insights");
    expect(landingNavItem(demoPersonas.cora)?.href).toBe("/");
    expect(landingNavItem(demoPersonas.drLee)?.href).toBe("/");
    expect(landingNavItem(demoPersonas.ava)?.href).toBe("/");
    expect(landingNavItem(null)).toBeUndefined();
  });

  it("falls back to Home when the role's landing screen is not one the user may open", () => {
    const withoutInsights: CurrentUser = {
      ...demoPersonas.omar,
      permissions: demoPersonas.omar.permissions.filter(
        (permission) => permission !== "insights.read",
      ),
    };
    expect(landingNavItem(withoutInsights)?.id).toBe("home");
  });

  it("names only screens of the navigation", () => {
    const ids = new Set(navigation.map((item) => item.id));
    for (const id of Object.values(landingByRole)) {
      expect(ids).toContain(id);
    }
  });
});

describe("groupNavigation", () => {
  it("groups the items in display order and leaves out empty groups", () => {
    const groups = groupNavigation(visibleNavigation(demoPersonas.ava));

    expect(groups.map(({ label, items }) => [label, items.length])).toEqual([
      ["Workspace", 2],
      ["Oversight", 1],
    ]);
  });
});

describe("activeNavItem", () => {
  it("selects the item whose screen contains the path", () => {
    expect(activeNavItem(navigation, "/")?.id).toBe("home");
    expect(activeNavItem(navigation, "/cases")?.id).toBe("cases");
    expect(activeNavItem(navigation, "/cases/42/care-plan")?.id).toBe("cases");
  });

  it("does not match a different screen that shares a prefix", () => {
    expect(activeNavItem(navigation, "/casesarchive")).toBeUndefined();
    expect(activeNavItem(navigation, "/unknown")).toBeUndefined();
  });
});

// The end-to-end tests (tests/e2e, #56) cannot import this module, so they assert each persona's navigation against a
// copy in tests/e2e/support/expected-navigation.json. These tests keep the copy in step with navigation.ts and the
// personas' permissions. Paths are relative to the Vitest root (src/Frontend).
describe("the end-to-end tests' navigation expectations", () => {
  const expected = JSON.parse(
    readFileSync(
      repoPath("tests/e2e/support/expected-navigation.json"),
      "utf8",
    ),
  ) as {
    screens: { label: string; href: string }[];
    personas: Record<string, string[]>;
    landing: Record<string, string>;
  };

  it("list the screens of the navigation, in order", () => {
    expect(expected.screens).toEqual(
      navigation.map(({ label, href }) => ({ label, href })),
    );
  });

  it("show each persona, by Keycloak user name, the navigation its permissions allow", () => {
    expect(expected.personas).toEqual({
      cora: labelsFor(demoPersonas.cora),
      "dr.lee": labelsFor(demoPersonas.drLee),
      omar: labelsFor(demoPersonas.omar),
      ava: labelsFor(demoPersonas.ava),
    });
  });

  it("land each persona, by Keycloak user name, on its role's landing screen", () => {
    expect(expected.landing).toEqual({
      cora: landingNavItem(demoPersonas.cora)?.label,
      "dr.lee": landingNavItem(demoPersonas.drLee)?.label,
      omar: landingNavItem(demoPersonas.omar)?.label,
      ava: landingNavItem(demoPersonas.ava)?.label,
    });
  });
});
