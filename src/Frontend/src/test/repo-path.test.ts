import { existsSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { repoPath } from "@/test/repo-path";

describe("repoPath", () => {
  it("resolves from the repository root, which holds the solution and the contracts", () => {
    expect(existsSync(repoPath("CareBridge.slnx"))).toBe(true);
    expect(existsSync(repoPath("contracts/openapi"))).toBe(true);
  });

  it("returns an absolute path, whatever the working directory", () => {
    expect(path.isAbsolute(repoPath("contracts/events"))).toBe(true);
  });
});
