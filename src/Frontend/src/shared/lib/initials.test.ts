import { describe, expect, it } from "vitest";
import { initials } from "@/shared/lib/initials";

describe("initials", () => {
  it.each([
    ["Dr. Lee", "DL"],
    ["Cora", "CO"],
    ["ava maria lopez", "AM"],
    ["  ", ""],
  ])("%j -> %j", (name, expected) => {
    expect(initials(name)).toBe(expected);
  });
});
