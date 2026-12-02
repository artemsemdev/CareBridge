import { describe, expect, it } from "vitest";
import { demoPersonas } from "@/shared/auth/demo-personas";
import type { CurrentUser } from "@/shared/auth/types";
import {
  activeNavItem,
  groupNavigation,
  navigation,
  visibleNavigation,
} from "@/shared/layout/navigation";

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
