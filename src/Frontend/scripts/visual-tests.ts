// Runs the visual regression tests (playwright.config.ts) in the official Playwright container, so the screenshots
// are rendered by the same browser build, fonts and font rendering everywhere: on a developer's Mac, on Linux and in
// CI. The image tag is the installed @playwright/test version, so updating Playwright updates the image too (and
// usually needs new baselines).
//
//   pnpm test:visual                                   compare with the committed baselines
//   pnpm test:visual:update                            write new baselines (review them before committing)
//   pnpm test:visual -- --grep "App shell"             any further arguments go to `playwright test`
//   node scripts/visual-tests.ts --project=a11y        the accessibility checks (#94), in the container as CI runs them
//
// The container is always linux/arm64, the platform of the committed baselines: Chromium's rendering can differ
// between CPU architectures, so every run must use the same one. arm64 runs natively on Apple silicon and on CI's
// arm64 runner (the web-visual job); on an x86-64 machine Docker emulates it (QEMU), which is slow and may crash
// Chromium, so take new baselines from CI there (README.md, "Visual regression tests"). Build Storybook first
// (`pnpm build-storybook`). Requires Docker.
import { spawnSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import process from "node:process";

const { version } = JSON.parse(
  readFileSync("node_modules/@playwright/test/package.json", "utf8"),
) as { version: string };
const image = `mcr.microsoft.com/playwright:v${version}-noble`;
const platform = "linux/arm64";

if (!existsSync("storybook-static/index.json")) {
  console.error(
    "storybook-static/ is missing: build Storybook first with `pnpm build-storybook`.",
  );
  process.exit(1);
}

// pnpm passes a literal "--" before the user's arguments when they use `pnpm test:visual -- ...`.
const playwrightArguments = process.argv.slice(2).filter((arg) => arg !== "--");

const user =
  typeof process.getuid === "function" && typeof process.getgid === "function"
    ? ["--user", `${String(process.getuid())}:${String(process.getgid())}`]
    : [];

const dockerArguments = [
  "run",
  "--rm",
  "--init",
  // Chromium needs more shared memory than Docker's default 64 MB.
  "--ipc=host",
  `--platform=${platform}`,
  // Files the tests write (baselines, report) belong to the current user, not root.
  ...user,
  "--env=HOME=/tmp",
  ...(process.env.CI === undefined ? [] : ["--env=CI"]),
  `--volume=${process.cwd()}:/work`,
  "--workdir=/work",
  image,
  "node",
  "node_modules/@playwright/test/cli.js",
  "test",
  ...playwrightArguments,
];

console.log(
  `Running playwright test ${playwrightArguments.join(" ")} in ${image} (${platform})`,
);
const result = spawnSync("docker", dockerArguments, { stdio: "inherit" });
if (result.error !== undefined) {
  console.error(`Could not start Docker: ${result.error.message}`);
  process.exit(1);
}
process.exit(result.status ?? 1);
