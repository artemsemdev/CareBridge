/**
 * The authenticated OWASP ZAP baseline scan (#93, .github/workflows/zap.yml, docs/security/threat-model.md):
 *
 * 1. starts the AppHost as the E2E global setup does (support/apphost.ts), but with the production SPA build
 *    (src/Frontend/dist, `pnpm build`) served by the BFF instead of the Vite dev server, so the scan sees the headers and
 *    the Content Security Policy that a deployment serves (`--AppHost:IncludeWeb=false`, `Bff__Spa__RootPath`);
 * 2. signs a persona in through Keycloak's real form with Playwright, as the E2E tests do, and opens every screen of the
 *    navigation and a demo case with each of its tabs, recording the same-origin GET requests the SPA makes: the
 *    authenticated pages and `/api` routes the scan should cover;
 * 3. runs ZAP's baseline scan (spider and passive rules only, no attacks) in Docker against the BFF. The hook
 *    (.zap/hooks.py) adds the session cookie and `X-CSRF: 1` to every request ZAP sends and seeds the recorded URLs; the
 *    cookie is passed as an environment variable, never on a command line;
 * 4. stops the AppHost, writes results/zap/summary.md and fails when the report has a finding of medium risk or higher
 *    that .zap/rules.tsv does not accept, or when the scan was not authenticated.
 *
 * Usage (from tests/e2e, after `dotnet build CareBridge.slnx -c Release` and `pnpm build` in src/Frontend):
 * `node scripts/zap-scan.ts`. Environment: E2E_BUILD_CONFIGURATION (Release on CI), ZAP_PERSONA (default omar, whose
 * role opens every screen), ZAP_IMAGE (default ghcr.io/zaproxy/zaproxy:stable), ZAP_TARGET (the BFF's address as the
 * ZAP container reaches it; default https://localhost:7100 with host networking on Linux,
 * https://host.docker.internal:7100 elsewhere). With E2E_BASE_URL the scan runs against that environment instead and
 * starts nothing; the persona's password must then be set (README.md).
 */
import { spawn } from "node:child_process";
import {
  copyFileSync,
  chmodSync,
  existsSync,
  mkdirSync,
  readFileSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import path from "node:path";
import { chromium } from "@playwright/test";
import type { Page } from "@playwright/test";
import { startAppHost } from "../support/apphost.ts";
import type { RunningAppHost } from "../support/apphost.ts";
import { environment, isLoopback } from "../support/environment.ts";
import { loginPageFor } from "../support/pages/login-page.ts";
import { personas, screens } from "../support/personas.ts";
import type { PersonaKey } from "../support/personas.ts";
import { waitUntilReady } from "../support/readiness.ts";

const repositoryRoot = path.resolve(import.meta.dirname, "..", "..", "..");
const configDirectory = path.join(repositoryRoot, ".zap");
const spaBuild = path.join(repositoryRoot, "src", "Frontend", "dist");
const outputDirectory = path.join(import.meta.dirname, "..", "results", "zap");

/** The BFF's session cookie (ADR-018 §1). */
const sessionCookie = "__Host-carebridge-session";

/** A demo case (docs/developer/demo-data.md) with readings, alerts and a care plan: its tabs call most case routes. */
const demoCase = "/cases/0190d000-0000-7000-8000-000000900001";

/** Requests the recorder never hands to ZAP: the live hub (a WebSocket) and anything that ends the session. */
const notSeeded = /^\/bff\/(hubs|logout)/i;

const log = (message: string) => {
  console.log(`[zap] ${message}`);
};

function personaKey(): PersonaKey {
  const key = (process.env.ZAP_PERSONA ?? "omar").trim();
  if (!(key in personas)) {
    throw new Error(
      `ZAP_PERSONA must be one of ${Object.keys(personas).join(", ")}, not "${key}".`,
    );
  }
  return key as PersonaKey;
}

function zapTarget(): string {
  const configured = process.env.ZAP_TARGET?.trim();
  if (configured !== undefined && configured !== "") {
    return configured.replace(/\/+$/, "");
  }
  if (!isLoopback(environment.baseUrl) || process.platform === "linux") {
    return environment.baseUrl;
  }
  // Docker Desktop (macOS, Windows) has no host network; the host's loopback is host.docker.internal.
  const url = new URL(environment.baseUrl);
  url.hostname = "host.docker.internal";
  return url.origin;
}

async function settle(page: Page): Promise<void> {
  try {
    await page.waitForLoadState("networkidle", { timeout: 15_000 });
  } catch {
    // A screen that keeps polling never idles; what it requested so far is recorded.
  }
}

/** Signs the persona in, opens every screen it may see and the demo case's tabs, and returns the session and URLs. */
async function browse(
  key: PersonaKey,
): Promise<{ cookie: string; paths: string[] }> {
  const persona = personas[key];
  const browser = await chromium.launch();
  try {
    const context = await browser.newContext({
      baseURL: environment.baseUrl,
      ignoreHTTPSErrors:
        environment.ignoreHttpsErrors || isLoopback(environment.baseUrl),
    });
    const page = await context.newPage();
    const origin = new URL(environment.baseUrl).origin;
    const recorded = new Set<string>();
    page.on("request", (request) => {
      const url = new URL(request.url());
      if (
        url.origin === origin &&
        request.method() === "GET" &&
        !notSeeded.test(url.pathname)
      ) {
        recorded.add(`${url.pathname}${url.search}`);
      }
    });

    await page.goto("/bff/login?returnUrl=%2F");
    await loginPageFor(page).signIn(persona);
    await page.waitForURL((url) => url.origin === origin, { timeout: 30_000 });
    await settle(page);

    const visible = screens.filter((screen) =>
      persona.navigation.includes(screen.label),
    );
    for (const screen of visible) {
      log(`opening ${screen.href}`);
      await page.goto(screen.href);
      await settle(page);
    }
    if (persona.navigation.includes("Cases")) {
      log(`opening ${demoCase} and its tabs`);
      await page.goto(demoCase);
      await settle(page);
      const tabs = page.getByRole("tab");
      const count = await tabs.count();
      for (let index = 0; index < count; index++) {
        await tabs.nth(index).click();
        await settle(page);
      }
    }

    const cookie = (await context.cookies()).find(
      (candidate) => candidate.name === sessionCookie,
    );
    if (cookie === undefined) {
      throw new Error(
        `Signed in as ${persona.displayName}, but the browser has no ${sessionCookie} cookie.`,
      );
    }
    return {
      cookie: `${cookie.name}=${cookie.value}`,
      paths: [...recorded].toSorted(),
    };
  } finally {
    await browser.close();
  }
}

function runZap(target: string, cookie: string): Promise<number> {
  const image = process.env.ZAP_IMAGE ?? "ghcr.io/zaproxy/zaproxy:stable";
  const network =
    process.platform === "linux" && isLoopback(target)
      ? ["--network", "host"]
      : [];
  const options = [
    "run",
    "--rm",
    ...network,
    "--volume",
    `${outputDirectory}:/zap/wrk:rw`,
    // By name only: docker reads the values from its own environment, so the session never appears in a command line.
    "--env",
    "ZAP_SESSION_COOKIE",
    "--env",
    "ZAP_SEED_FILE",
    image,
    "zap-baseline.py",
    "-t",
    target,
    "-c",
    "rules.tsv",
    "--hook=/zap/wrk/hooks.py",
    // Report every alert, warn on all of them; the gate below decides by risk.
    "-I",
    "-m",
    "3",
    "-T",
    "10",
    "-J",
    "zap-report.json",
    "-r",
    "zap-report.html",
    "-w",
    "zap-report.md",
    "--autooff",
  ];
  log(`docker ${options.join(" ")}`);
  const child = spawn("docker", options, {
    stdio: "inherit",
    env: {
      ...process.env,
      ZAP_SESSION_COOKIE: cookie,
      ZAP_SEED_FILE: "/zap/wrk/seed-urls.txt",
    },
  });
  return new Promise((resolve, reject) => {
    child.once("error", reject);
    child.once("exit", (code) => {
      resolve(code ?? 3);
    });
  });
}

interface ZapAlert {
  pluginid: string;
  alertRef?: string;
  name: string;
  riskcode: string;
  confidence: string;
  riskdesc: string;
  count: string;
  instances?: { uri: string; method: string }[];
}

interface ZapReport {
  site?: { "@name": string; alerts: ZapAlert[] }[];
}

interface Coverage {
  messages: number;
  api: Record<string, number>;
  bff: Record<string, number>;
}

/** The plugin ids and alert references that .zap/rules.tsv accepts (IGNORE), each with its reason. */
function acceptedRules(): Map<string, string> {
  const accepted = new Map<string, string>();
  for (const line of readFileSync(
    path.join(configDirectory, "rules.tsv"),
    "utf8",
  ).split("\n")) {
    if (line.startsWith("#") || line.trim() === "") {
      continue;
    }
    // <id> <level> (<rule name>) <reason>
    const [id, action, name, reason] = line.trimEnd().split("\t");
    if (id !== undefined && action === "IGNORE") {
      accepted.set(id, reason ?? name ?? "");
    }
  }
  return accepted;
}

const riskNames = ["Informational", "Low", "Medium", "High"] as const;

/** Writes summary.md and returns the problems that fail the scan. */
function summarize(zapExitCode: number): string[] {
  const reportFile = path.join(outputDirectory, "zap-report.json");
  if (!existsSync(reportFile)) {
    return [`ZAP wrote no report (exit code ${String(zapExitCode)}).`];
  }
  const report = JSON.parse(readFileSync(reportFile, "utf8")) as ZapReport;
  const coverageFile = path.join(outputDirectory, "zap-coverage.json");
  const coverage = existsSync(coverageFile)
    ? (JSON.parse(readFileSync(coverageFile, "utf8")) as Coverage)
    : undefined;
  const accepted = acceptedRules();

  const alerts = (report.site ?? []).flatMap((site) => site.alerts);
  const rows = alerts
    .map((alert) => {
      const ruleKey =
        alert.alertRef !== undefined && accepted.has(alert.alertRef)
          ? alert.alertRef
          : alert.pluginid;
      return {
        alert,
        risk: Number.parseInt(alert.riskcode, 10),
        acceptedBecause: accepted.get(ruleKey),
      };
    })
    .toSorted(
      (a, b) => b.risk - a.risk || a.alert.name.localeCompare(b.alert.name),
    );

  const problems: string[] = [];
  for (const row of rows) {
    // Confidence 0 is "false positive", set by an alert filter.
    if (
      row.risk >= 2 &&
      row.acceptedBecause === undefined &&
      row.alert.confidence !== "0"
    ) {
      problems.push(
        `${riskNames[row.risk] ?? row.alert.riskcode}: ${row.alert.name} (${row.alert.alertRef ?? row.alert.pluginid})`,
      );
    }
  }

  const ok2xx = (counts: Record<string, number> | undefined) =>
    Object.entries(counts ?? {})
      .filter(([status]) => status.startsWith("2"))
      .reduce((sum, [, count]) => sum + count, 0);
  if (coverage === undefined) {
    problems.push("The hook wrote no coverage (zap-coverage.json).");
  } else if (ok2xx(coverage.api) === 0) {
    problems.push(
      "No /api request of the scan succeeded: the scan was not authenticated.",
    );
  }

  const lines = [
    "### OWASP ZAP baseline scan (authenticated)",
    "",
    `Persona: ${personas[personaKey()].displayName}. Passive rules only; the gate fails on medium or higher risk unless .zap/rules.tsv accepts the rule with a reason (docs/security/threat-model.md).`,
    "",
  ];
  if (coverage !== undefined) {
    const format = (counts: Record<string, number>) =>
      Object.entries(counts)
        .toSorted()
        .map(([status, count]) => `${status}: ${String(count)}`)
        .join(", ") || "none";
    lines.push(
      `Requests ZAP sent or recorded: ${String(coverage.messages)}. Under /api, by status: ${format(coverage.api)}. Under /bff: ${format(coverage.bff)}.`,
      "",
    );
  }
  lines.push(
    "| Risk | Alert | Rule | Instances | Gate |",
    "|---|---|---|---|---|",
  );
  for (const row of rows) {
    const gate =
      row.acceptedBecause !== undefined
        ? `accepted: ${row.acceptedBecause}`
        : row.risk >= 2
          ? "**fails**"
          : "reported";
    lines.push(
      `| ${riskNames[row.risk] ?? row.alert.riskcode} | ${row.alert.name} | ${row.alert.alertRef ?? row.alert.pluginid} | ${row.alert.count} | ${gate} |`,
    );
  }
  if (rows.length === 0) {
    lines.push("| | No alerts | | | |");
  }
  lines.push(
    "",
    problems.length === 0
      ? "Result: **passed**."
      : `Result: **failed**.\n\n${problems.map((problem) => `- ${problem}`).join("\n")}`,
    "",
  );
  writeFileSync(path.join(outputDirectory, "summary.md"), lines.join("\n"));
  return problems;
}

async function main(): Promise<number> {
  const key = personaKey();
  rmSync(outputDirectory, { recursive: true, force: true });
  mkdirSync(outputDirectory, { recursive: true });
  // The ZAP container runs as its own user (uid 1000) and writes its reports here.
  chmodSync(outputDirectory, 0o777);
  for (const file of ["rules.tsv", "hooks.py"]) {
    copyFileSync(
      path.join(configDirectory, file),
      path.join(outputDirectory, file),
    );
  }

  let appHost: RunningAppHost | undefined;
  try {
    if (environment.managesAppHost) {
      if (!existsSync(path.join(spaBuild, "index.html"))) {
        throw new Error(
          "The SPA is not built (src/Frontend/dist/index.html is missing): run `pnpm build` in src/Frontend first.",
        );
      }
      // The BFF inherits the AppHost's environment and serves the build from wwwroot as in a deployment.
      process.env.Bff__Spa__RootPath = spaBuild;
      appHost = startAppHost({
        baseUrl: environment.baseUrl,
        configuration: environment.buildConfiguration,
        extraArguments: ["--AppHost:IncludeWeb=false"],
      });
      log(`starting the AppHost; its log is ${appHost.logFile}`);
      const running = appHost;
      await waitUntilReady({
        baseUrl: environment.baseUrl,
        timeoutSeconds: environment.startupTimeoutSeconds,
        isAlive: () => running.isRunning(),
        log,
      });
      Object.assign(process.env, appHost.testEnvironment);
    } else {
      await waitUntilReady({
        baseUrl: environment.baseUrl,
        timeoutSeconds: environment.startupTimeoutSeconds,
        log,
      });
    }

    const { cookie, paths } = await browse(key);
    const target = zapTarget();
    writeFileSync(
      path.join(outputDirectory, "seed-urls.txt"),
      `${paths.map((recorded) => `${target}${recorded}`).join("\n")}\n`,
    );
    log(`recorded ${String(paths.length)} URLs; scanning ${target}`);

    const exitCode = await runZap(target, cookie);
    log(`ZAP finished with exit code ${String(exitCode)}`);
    const problems = summarize(exitCode);
    console.log(readFileSync(path.join(outputDirectory, "summary.md"), "utf8"));
    return problems.length === 0 ? 0 : 1;
  } finally {
    if (appHost !== undefined) {
      log("stopping the AppHost");
      await appHost.stop();
    }
  }
}

process.exitCode = await main();
