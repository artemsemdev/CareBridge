import { spawn, execFileSync } from "node:child_process";
import type { ChildProcess } from "node:child_process";
import { randomInt } from "node:crypto";
import {
  existsSync,
  mkdirSync,
  openSync,
  readFileSync,
  rmSync,
  writeFileSync,
} from "node:fs";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import {
  appendResourceUsage,
  captureContainerLogs,
  describeContainers,
  tailOf,
} from "./containers.ts";
import { allPersonas } from "./personas.ts";

/**
 * Starts the CareBridge AppHost for a test run and stops it again (global-setup.ts): `dotnet run` of the built AppHost
 * with throwaway containers, every Aspire parameter generated for this run and passed as an environment variable, and
 * an isolated Aspire secrets file, so the run never reads or writes the developer's own secrets.
 */

const repositoryRoot = path.resolve(import.meta.dirname, "..", "..", "..");
const appHostProject = path.join(
  repositoryRoot,
  "src",
  "AppHost",
  "CareBridge.AppHost",
);
/** The run's own files: the AppHost log and the isolated secrets file. CI uploads the log with the report. */
export const resultsDirectory = path.join(import.meta.dirname, "..", "results");

/** The Aspire parameters with generated values, other than the persona passwords and the BFF client secret. */
const infrastructureSecrets = [
  // Keycloak's admin user (Aspire's default parameter of AddKeycloak).
  "keycloak-password",
  // The device simulator's client secret (#73); the simulator waits for its Start button, but Keycloak imports it.
  "keycloak-device-simulator-secret",
  // PostgreSQL 18, the v2 contexts' and the BFF's server.
  "postgres-password",
  // The SQL Server (Azure SQL Edge on arm64) behind the Service Bus emulator.
  "messaging-sql-pwd",
] as const;

/** The parameter that holds the BFF's client secret (CareBridgeIdentityHostingExtensions.BffClientSecretParameterName). */
const bffClientSecretParameter = "keycloak-bff-secret";

const alphabet =
  "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789" as const;

/**
 * A random secret of letters and digits, as the AppHost generates them (CareBridgeIdentityHostingExtensions): the realm
 * file substitutes the values into JSON unescaped. It always has an upper-case letter, a lower-case letter and a digit,
 * which SQL Server's password policy requires.
 */
function generateSecret(length = 24): string {
  const characters = Array.from(
    { length },
    () => alphabet[randomInt(alphabet.length)],
  );
  characters[0] = "ABCDEFGHJKLMNPQRSTUVWXYZ"[randomInt(24)];
  characters[1] = "abcdefghijkmnopqrstuvwxyz"[randomInt(25)];
  characters[2] = "23456789"[randomInt(8)];
  return characters.join("");
}

export interface AppHostOptions {
  /** The BFF's URL (AppHost:BffUrl); the readiness checks probe it. */
  baseUrl: string;
  /** The build configuration of the AppHost (`dotnet run --no-build -c`). */
  configuration: string;
  /** Extra AppHost arguments from E2E_APPHOST_ARGS, for example `--AppHost:StartDeviceSimulator=true`. */
  extraArguments: readonly string[];
  /** Where the run's own files go (the logs, the secrets file). Default: tests/e2e/results. */
  resultsDirectory?: string;
  /** Environment variables for the AppHost, set last: they override the defaults below (the BFF's rate limit). */
  extraEnvironment?: Readonly<Record<string, string>>;
}

export interface RunningAppHost {
  /** The environment variables the tests need (the persona passwords). */
  readonly testEnvironment: Readonly<Record<string, string>>;
  /**
   * The generated secret of the device simulator's client (`keycloak-device-simulator-secret`): the performance tests
   * (tests/performance) take client credentials tokens with it, as the simulator does.
   */
  readonly deviceSimulatorSecret: string;
  /** The console output of `dotnet run`. */
  readonly logFile: string;
  /** The Aspire log of the run, with every resource's output: `stop` copies it here, generated secrets masked. */
  readonly aspireLogFile: string;
  /**
   * The run's container diagnostics (support/containers.ts): `stop` writes the Service Bus emulator's and its SQL
   * Server's Docker logs here (`messaging.log`, `messaging-mssql.log`), every container's with `allContainerLogs`, and
   * `recordResourceUsage` their memory use (`stats.txt`).
   */
  readonly containerLogsDirectory: string;
  /** Whether the AppHost process is still running. */
  isRunning(): boolean;
  /** Appends the CPU and memory use of the run's containers to `stats.txt`, under a heading. */
  recordResourceUsage(heading: string): void;
  /**
   * Stops the AppHost and waits until its containers are gone. Before that it saves the emulator's and its SQL
   * Server's logs, and every container's with `allContainerLogs` (for a start that failed).
   */
  stop(options?: { allContainerLogs?: boolean }): Promise<void>;
}

/** Docker containers that exist now (IDs), to tell this run's containers from others afterwards. */
function listContainers(): Set<string> {
  try {
    const output = execFileSync("docker", ["ps", "--all", "--quiet"], {
      encoding: "utf8",
    });
    return new Set(output.split("\n").filter((id) => id !== ""));
  } catch {
    return new Set();
  }
}

/** ANSI escape sequences (colours, bold), which the Aspire CLI writes even when its output is a file. */
// eslint-disable-next-line no-control-regex
const ansiEscape = /\u001b\[[0-9;]*[A-Za-z]/g;

/**
 * `dotnet run` hands an Aspire 17 AppHost to the Aspire CLI, which writes the resources' output to its own log under
 * ~/.aspire/logs and prints that path: "Logs: <path>" once the AppHost is up, "See logs at <path>" when it fails to
 * start. The copy goes next to the AppHost log, where CI uploads it, with the run's generated secrets replaced by "***".
 */
function copyAspireLog(
  appHostLog: string,
  destination: string,
  secrets: readonly string[],
): void {
  const output = (
    existsSync(appHostLog) ? readFileSync(appHostLog, "utf8") : ""
  ).replace(ansiEscape, "");
  const source = /(?:Logs:|See logs at)\s+(\S+\.log)/.exec(output)?.[1];
  if (source === undefined || !existsSync(source)) {
    return;
  }
  let content = readFileSync(source, "utf8");
  for (const secret of secrets) {
    content = content.replaceAll(secret, "***");
  }
  writeFileSync(destination, content);
}

function tail(file: string, lines = 60): string {
  if (!existsSync(file)) {
    return "(no log)";
  }
  return readFileSync(file, "utf8").split("\n").slice(-lines).join("\n");
}

/**
 * Starts the AppHost: `dotnet run --no-build` of src/AppHost/CareBridge.AppHost in its own process group, with
 * AppHost:PersistData=false (no Docker volumes) and every generated parameter set through `Parameters__<name>`.
 */
export function startAppHost(options: AppHostOptions): RunningAppHost {
  const assembly = path.join(
    appHostProject,
    "bin",
    options.configuration,
    "net11.0",
    "CareBridge.AppHost.dll",
  );
  if (!existsSync(assembly)) {
    throw new Error(
      `The AppHost is not built (${path.relative(repositoryRoot, assembly)} is missing). Build the solution first: ` +
        `dotnet build CareBridge.slnx -c ${options.configuration}`,
    );
  }

  const results = options.resultsDirectory ?? resultsDirectory;
  mkdirSync(results, { recursive: true });
  const logFile = path.join(results, "apphost.log");
  const aspireLogFile = path.join(results, "aspire.log");
  rmSync(aspireLogFile, { force: true });
  const secretsFile = path.join(results, "aspire-secrets.json");
  rmSync(secretsFile, { force: true });
  const containerLogsDirectory = path.join(results, "containers");
  rmSync(containerLogsDirectory, { recursive: true, force: true });

  const parameters: Record<string, string> = {};
  const testEnvironment: Record<string, string> = {};
  for (const persona of allPersonas) {
    const password = generateSecret();
    parameters[persona.passwordParameter] = password;
    testEnvironment[persona.passwordVariable] = password;
  }
  for (const name of [bffClientSecretParameter, ...infrastructureSecrets]) {
    parameters[name] = generateSecret();
  }

  // `dotnet run` hands an Aspire 17 AppHost to the Aspire CLI as `aspire run --project <csproj> --no-build -- <args>`
  // (the run hook in Aspire.Hosting.AppHost.targets): `--configuration` does not cross it. The CLI evaluates the project
  // to find the built AppHost and, when that file is missing, falls back to its own `dotnet run --no-build`, both in
  // the default configuration, Debug: a Release-only build then fails with "bin/Debug/net11.0/CareBridge.AppHost ...
  // No such file or directory". MSBuild reads environment variables as properties, so `Configuration` reaches both.
  // Any other spelling of the variable is dropped first (ci.yml sets CONFIGURATION), so the value is unambiguous.
  const inherited = Object.fromEntries(
    Object.entries(process.env).filter(
      ([name]) => name.toLowerCase() !== "configuration",
    ),
  );
  const environment: NodeJS.ProcessEnv = {
    ...inherited,
    Configuration: options.configuration,
    // Aspire stores generated parameters and the dashboard keys in a secrets file per AppHost
    // (~/.aspire/secrets/carebridge-apphost). This run gets its own, deleted afterwards.
    ASPIRE_SECRETS_FILE: secretsFile,
    ASPIRE_VERSION_CHECK_DISABLED: "true",
    DOTNET_CLI_TELEMETRY_OPTOUT: "true",
    ASPIRE_CLI_TELEMETRY_OPTOUT: "true",
    DOTNET_NOLOGO: "true",
    // The BFF's rate limit per user (Bff:RateLimiting:PermitLimit, 300 requests a minute), raised for the run: the
    // suite is four browsers at once, nearly all signed in as Cora, and seeds through the BFF as her too, so one
    // persona makes several people's requests. The limit itself is tested in tests/Bff.Tests. The BFF inherits the
    // AppHost's environment.
    Bff__RateLimiting__PermitLimit: "1200",
    // Care Management's milestone scheduler (CareManagement:MilestoneScheduler:Interval, every 15 minutes) runs every
    // 5 seconds, so a milestone a test's case has already missed (discharged days ago) is marked missed within seconds
    // of the intake: the missed-milestone journey (tests/journeys) needs no fake clock. Care Management inherits the
    // AppHost's environment too; the scheduler itself is tested on a fake clock in tests/CareManagement.Api.Tests.
    CareManagement__MilestoneScheduler__Interval: "00:00:05",
    ...options.extraEnvironment,
  };
  for (const [name, value] of Object.entries(parameters)) {
    environment[`Parameters__${name}`] = value;
  }

  const appHostArguments = [
    // Throwaway containers: no Docker volumes, so generated passwords never meet data from another run.
    "--AppHost:PersistData=false",
    `--AppHost:BffUrl=${options.baseUrl}`,
    ...options.extraArguments,
  ];

  const containersBefore = listContainers();
  /** The containers this run created (DCP names them after their resources, `messaging-mssql-jmsvsmfq`). */
  const runContainers = () =>
    [...listContainers()].filter((id) => !containersBefore.has(id));
  const log = openSync(logFile, "w");
  const child: ChildProcess = spawn(
    "dotnet",
    [
      "run",
      "--project",
      appHostProject,
      "--no-build",
      "--configuration",
      options.configuration,
      // The dashboard over plain HTTP (http://localhost:15000): no certificate needed for it.
      "--launch-profile",
      "http",
      "--",
      ...appHostArguments,
    ],
    {
      cwd: repositoryRoot,
      env: environment,
      // Its own process group: stop() signals the whole tree (dotnet run, the AppHost and DCP), as Ctrl+C in a
      // terminal would, and a Ctrl+C of Playwright does not reach it before the teardown runs.
      detached: true,
      stdio: ["ignore", log, log],
    },
  );
  const pid = child.pid;
  if (pid === undefined) {
    throw new Error("dotnet could not be started. Is the .NET SDK on PATH?");
  }

  let exited = false;
  const exit = new Promise<void>((resolve) => {
    child.once("exit", () => {
      exited = true;
      resolve();
    });
  });

  // Last resort if the test runner dies without running the teardown: kill the AppHost, whose DCP then removes the
  // containers it started.
  const killOnExit = () => {
    if (!exited) {
      try {
        process.kill(-pid, "SIGKILL");
      } catch {
        // Already gone.
      }
    }
  };
  process.once("exit", killOnExit);

  const signal = (name: NodeJS.Signals) => {
    try {
      process.kill(-pid, name);
    } catch {
      // The group is already gone.
    }
  };

  const waitForExit = async (milliseconds: number) =>
    Promise.race([
      exit.then(() => true),
      delay(milliseconds).then(() => false),
    ]);

  return {
    testEnvironment,
    deviceSimulatorSecret: parameters["keycloak-device-simulator-secret"] ?? "",
    logFile,
    aspireLogFile,
    containerLogsDirectory,
    isRunning: () => !exited,
    recordResourceUsage(heading: string) {
      appendResourceUsage(
        runContainers(),
        path.join(containerLogsDirectory, "stats.txt"),
        heading,
      );
    },
    async stop(stopOptions?: { allContainerLogs?: boolean }) {
      process.removeListener("exit", killOnExit);
      // The containers' logs go with them when DCP removes them: save them first (#276).
      const containers = runContainers();
      appendResourceUsage(
        containers,
        path.join(containerLogsDirectory, "stats.txt"),
        "before stopping",
      );
      captureContainerLogs({
        ids: containers,
        directory: containerLogsDirectory,
        secrets: Object.values(parameters),
        all: stopOptions?.allContainerLogs ?? false,
      });
      if (!exited) {
        // Ctrl+C: the AppHost stops its resources and DCP removes the containers.
        signal("SIGINT");
        if (!(await waitForExit(90_000))) {
          console.warn(
            "[e2e] The AppHost did not stop within 90 s of SIGINT; sending SIGTERM.",
          );
          signal("SIGTERM");
          if (!(await waitForExit(30_000))) {
            console.warn(
              "[e2e] The AppHost did not stop within 30 s of SIGTERM; killing it.",
            );
            signal("SIGKILL");
            await waitForExit(10_000);
          }
        }
      }
      rmSync(secretsFile, { force: true });
      copyAspireLog(logFile, aspireLogFile, Object.values(parameters));

      // DCP removes the containers asynchronously; wait until none that this run created is left.
      const deadline = Date.now() + 120_000;
      let leftover: string[];
      do {
        leftover = runContainers();
        if (leftover.length === 0) {
          return;
        }
        await delay(2_000);
      } while (Date.now() < deadline);

      throw new Error(
        "Containers started during the E2E run are still there after the AppHost stopped:\n" +
          `${describeContainers(leftover)
            .map(
              (container) =>
                `${container.id} ${container.name} ${container.image} ${container.status}`,
            )
            .join("\n")}\n` +
          `Remove them with: docker rm --force ${leftover.join(" ")}`,
      );
    },
  };
}

/**
 * The last lines of the Service Bus emulator's and its SQL Server's logs, once `stop` has saved them: the usual reason
 * the context APIs and the BFF stay `Waiting` is an emulator that never answers its health check (#276).
 */
export function messagingLogTail(running: RunningAppHost, lines = 25): string {
  return ["messaging", "messaging-mssql"]
    .map((resource) => {
      const file = path.join(running.containerLogsDirectory, `${resource}.log`);
      const content = tailOf(file, lines);
      return content === undefined
        ? `${resource}: no container log (the container never started, or was gone before stop).`
        : `The last lines of ${resource}'s container log (results/containers/${resource}.log):\n${content}`;
    })
    .join("\n\n");
}

/** The last lines of the run's log, for an error message: the Aspire log once `stop` has copied it. */
export function appHostLogTail(running: RunningAppHost): string {
  return tail(
    existsSync(running.aspireLogFile) ? running.aspireLogFile : running.logFile,
  );
}
