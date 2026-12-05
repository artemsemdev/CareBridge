/**
 * Runs the performance tests (#91) against a fresh AppHost: `node tests/performance/run.ts` from the repository root,
 * after `dotnet build CareBridge.slnx -c Release`.
 *
 * 1. Starts the AppHost as the end-to-end tests do (tests/e2e/support/apphost.ts): throwaway containers, every Aspire
 *    parameter generated for the run, an isolated secrets file. Without the SPA (`AppHost:IncludeWeb=false`): k6 calls
 *    the APIs, and the Vite dev server would only take CPU from them.
 * 2. Waits until every resource is healthy (`aspire describe`) and reads the monitoring API's and Keycloak's URLs.
 * 3. Runs k6 (carebridge.js) with the URLs, the personas' passwords and the device client's secret in its environment.
 * 4. Cross-checks k6's client-side latencies with the services' own server spans from the dashboard (`aspire otel
 *    spans`), and exports the trace of the first alert probe (`aspire otel traces`).
 * 5. Stops the AppHost and exits with k6's exit code: 99 when a budget failed.
 *
 * Everything lands in tests/performance/results (gitignored), which CI uploads.
 */
import { execFileSync, spawn } from "node:child_process";
import { randomBytes } from "node:crypto";
import { existsSync, mkdirSync, rmSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { startAppHost } from "../e2e/support/apphost.ts";
import type { RunningAppHost } from "../e2e/support/apphost.ts";
import { personas } from "../e2e/support/personas.ts";
import { crossCheck, exportErrorLogs } from "./otel.ts";

const repositoryRoot = path.resolve(import.meta.dirname, "..", "..");
const resultsDirectory = path.join(import.meta.dirname, "results");
const appHostProject = path.join(
  repositoryRoot,
  "src",
  "AppHost",
  "CareBridge.AppHost",
  "CareBridge.AppHost.csproj",
);
const baseUrl = "https://localhost:7100";

/** The resources the scenarios need, by their dashboard names; the run starts when every one is healthy. */
const requiredResources = [
  "keycloak",
  "bff",
  "care-management",
  "monitoring",
  "coordination",
  "notifications",
  "audit",
  "insights",
] as const;

const log = (message: string) => {
  console.log(`[perf] ${message}`);
};

/** A CLI from an environment variable, PATH or a known install folder. */
function tool(
  variable: string,
  name: string,
  fallbacks: readonly string[],
): string {
  const configured = process.env[variable];
  if (configured !== undefined && configured !== "") {
    return configured;
  }
  try {
    execFileSync(name, ["--version"], { stdio: "ignore" });
    return name;
  } catch {
    const found = fallbacks.find((candidate) => existsSync(candidate));
    if (found === undefined) {
      throw new Error(
        `${name} was not found. Install it, or set ${variable} to its path.`,
      );
    }
    return found;
  }
}

const aspire = tool("ASPIRE_CLI", "aspire", [
  path.join(homedir(), ".aspire", "bin", "aspire"),
  path.join(homedir(), ".dotnet", "tools", "aspire"),
]);
const k6 = tool("K6", "k6", []);

export interface DescribedResource {
  name: string;
  displayName: string;
  state?: string;
  healthStatus?: string;
  urls?: { name: string; url: string; isInternal?: boolean }[];
}

/** Every resource of the running AppHost (`aspire describe --format Json`). */
export function describe(): DescribedResource[] {
  const output = execFileSync(
    aspire,
    [
      "describe",
      "--apphost",
      appHostProject,
      "--format",
      "Json",
      "--non-interactive",
      "--nologo",
    ],
    { encoding: "utf8", stdio: ["ignore", "pipe", "pipe"], timeout: 60_000 },
  );
  return (JSON.parse(output) as { resources: DescribedResource[] }).resources;
}

/** Runs an aspire CLI command against the run's AppHost and returns its standard output. */
export function aspireCli(args: readonly string[]): string {
  return execFileSync(
    aspire,
    [...args, "--apphost", appHostProject, "--non-interactive", "--nologo"],
    {
      encoding: "utf8",
      stdio: ["ignore", "pipe", "pipe"],
      timeout: 120_000,
      maxBuffer: 512 * 1024 * 1024,
    },
  );
}

async function waitUntilHealthy(
  appHost: RunningAppHost,
  timeoutSeconds: number,
): Promise<DescribedResource[]> {
  const deadline = Date.now() + timeoutSeconds * 1000;
  let waitingFor = "the AppHost";
  let lastLog = 0;
  for (;;) {
    if (!appHost.isRunning()) {
      throw new Error(`The AppHost exited while waiting for ${waitingFor}.`);
    }
    try {
      const resources = describe();
      const pending = requiredResources.filter((name) => {
        const resource = resources.find(
          (candidate) => candidate.displayName === name,
        );
        return (
          resource?.state !== "Running" || resource.healthStatus !== "Healthy"
        );
      });
      if (pending.length === 0) {
        return resources;
      }
      waitingFor = pending.join(", ");
    } catch (error) {
      waitingFor = `aspire describe (${error instanceof Error ? (error.message.split("\n")[0] ?? "") : String(error)})`;
    }
    if (Date.now() > deadline) {
      throw new Error(
        `The AppHost was not healthy within ${String(timeoutSeconds)} s. Waiting for: ${waitingFor}.`,
      );
    }
    if (Date.now() - lastLog > 30_000) {
      log(`waiting for ${waitingFor}`);
      lastLog = Date.now();
    }
    await delay(5_000);
  }
}

function endpoint(
  resources: readonly DescribedResource[],
  name: string,
): string {
  const url = resources
    .find((resource) => resource.displayName === name)
    ?.urls?.find(
      (candidate) => candidate.name === "http" && candidate.isInternal !== true,
    )?.url;
  if (url === undefined) {
    throw new Error(`aspire describe shows no "http" URL for ${name}.`);
  }
  return url;
}

function runK6(environment: NodeJS.ProcessEnv): Promise<number> {
  return new Promise((resolve, reject) => {
    const child = spawn(
      k6,
      ["run", path.join(import.meta.dirname, "carebridge.js")],
      {
        cwd: repositoryRoot,
        env: environment,
        stdio: "inherit",
      },
    );
    child.once("error", reject);
    child.once("exit", (code, signal) => {
      resolve(code ?? (signal === null ? 1 : 130));
    });
  });
}

/** Exports the first probe's trace: the reading through monitoring, the rule evaluation and alert-raised's consumers. */
async function exportTrace(traceId: string): Promise<void> {
  // The consumers of alert-raised (coordination, notifications, audit, insights, the BFF) finish within seconds.
  await delay(10_000);
  try {
    const trace = aspireCli([
      "otel",
      "traces",
      "--trace-id",
      traceId,
      "--format",
      "Json",
    ]);
    writeFileSync(path.join(resultsDirectory, "probe-trace.json"), trace);
    log(`the first probe's trace (${traceId}) is in results/probe-trace.json`);
  } catch (error) {
    log(
      `could not export trace ${traceId}: ${error instanceof Error ? error.message : String(error)}`,
    );
  }
}

async function main(): Promise<number> {
  rmSync(resultsDirectory, { recursive: true, force: true });
  mkdirSync(resultsDirectory, { recursive: true });

  log("starting the AppHost (Release, without the SPA)");
  const started = Date.now();
  const appHost = startAppHost({
    baseUrl,
    configuration: process.env.PERF_BUILD_CONFIGURATION ?? "Release",
    extraArguments: ["--AppHost:IncludeWeb=false"],
    resultsDirectory,
    // The BFF's rate limit per user (300 a minute by default) is a guard against one runaway browser. The run is
    // two personas making a team's requests, so the limit is lifted to keep it out of the measurement.
    extraEnvironment: { Bff__RateLimiting__PermitLimit: "100000" },
  });

  // Once, whether the run ends or is interrupted. A container that outlives the AppHost is reported, not fatal: the
  // budgets' result is k6's, and the message names the container to remove.
  let stopping: Promise<void> | undefined;
  const stopAppHost = () => {
    stopping ??= (async () => {
      log("stopping the AppHost");
      try {
        await appHost.stop();
      } catch (error) {
        log(
          `the AppHost did not stop cleanly: ${error instanceof Error ? error.message : String(error)}`,
        );
      }
    })();
    return stopping;
  };
  const interrupted = () => {
    void stopAppHost().finally(() => process.exit(130));
  };
  process.once("SIGINT", interrupted);
  process.once("SIGTERM", interrupted);

  try {
    const resources = await waitUntilHealthy(
      appHost,
      Number(process.env.PERF_STARTUP_TIMEOUT_SECONDS ?? 600),
    );
    log(
      `the AppHost is healthy after ${String(Math.round((Date.now() - started) / 1000))} s`,
    );

    const traceId = randomBytes(16).toString("hex");
    const environment: NodeJS.ProcessEnv = {
      ...process.env,
      PERF_BASE_URL: baseUrl,
      PERF_MONITORING_URL: endpoint(resources, "monitoring"),
      PERF_KEYCLOAK_URL: endpoint(resources, "keycloak"),
      PERF_DEVICE_CLIENT_SECRET: appHost.deviceSimulatorSecret,
      PERF_PASSWORD_CORA:
        appHost.testEnvironment[personas.cora.passwordVariable],
      PERF_PASSWORD_OMAR:
        appHost.testEnvironment[personas.omar.passwordVariable],
      PERF_TRACE_ID: traceId,
      PERF_RESULTS_DIR: resultsDirectory,
    };
    log(
      `monitoring at ${environment.PERF_MONITORING_URL ?? ""}, Keycloak at ${environment.PERF_KEYCLOAK_URL ?? ""}`,
    );

    const exitCode = await runK6(environment);
    log(
      `k6 exited with ${String(exitCode)}${exitCode === 99 ? " (a budget failed)" : ""}`,
    );

    await exportTrace(traceId);
    try {
      crossCheck(aspireCli, resultsDirectory, log);
    } catch (error) {
      log(
        `the server-span cross-check failed: ${error instanceof Error ? error.message : String(error)}`,
      );
    }
    try {
      exportErrorLogs(aspireCli, resultsDirectory, log);
    } catch (error) {
      log(
        `the error logs could not be exported: ${error instanceof Error ? error.message : String(error)}`,
      );
    }
    return exitCode;
  } finally {
    process.removeListener("SIGINT", interrupted);
    process.removeListener("SIGTERM", interrupted);
    await stopAppHost();
  }
}

process.exitCode = await main();
