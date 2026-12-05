import { existsSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

/**
 * The absolute path of a file of the repository outside the SPA (a contract under contracts/, a context's README, the
 * E2E expectations), for the tests that check the SPA against it: `readFileSync(repoPath("contracts/events"))`.
 *
 * The root is the nearest folder above this module that holds `CareBridge.slnx`, not the working directory: StrykerJS
 * runs the tests in a copy of src/Frontend under src/Frontend/.stryker-tmp/sandbox-* (#95), where a path such as
 * `../../contracts` from the working directory points into src/Frontend. Walking up from this module finds the
 * repository from src/Frontend and from the sandbox alike.
 */
export function repoPath(relativePath: string): string {
  return path.join(repoRoot(), relativePath);
}

let cachedRoot: string | undefined;

function repoRoot(): string {
  if (cachedRoot !== undefined) return cachedRoot;
  let dir = path.dirname(fileURLToPath(import.meta.url));
  while (!existsSync(path.join(dir, "CareBridge.slnx"))) {
    const parent = path.dirname(dir);
    if (parent === dir) {
      throw new Error(
        "repoPath: no CareBridge.slnx above src/test/repo-path.ts; is the SPA outside the repository?",
      );
    }
    dir = parent;
  }
  cachedRoot = dir;
  return dir;
}
