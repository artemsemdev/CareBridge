import {
  appHostLogTail,
  messagingLogTail,
  startAppHost,
} from "./support/apphost.ts";
import { environment } from "./support/environment.ts";
import { allPersonas } from "./support/personas.ts";
import { waitUntilReady } from "./support/readiness.ts";

/**
 * Brings up the system under test before any test runs, and returns the teardown that stops it.
 *
 * - Without E2E_BASE_URL: starts the AppHost (support/apphost.ts) with generated persona passwords, waits until a
 *   sign-in can work (support/readiness.ts) and hands the passwords to the test workers as environment variables.
 * - With E2E_BASE_URL: checks that the environment is ready and that the persona passwords are set. Nothing is started
 *   or stopped.
 */
export default async function globalSetup(): Promise<
  (() => Promise<void>) | undefined
> {
  const log = (message: string) => {
    console.log(`[e2e] ${message}`);
  };

  if (!environment.managesAppHost) {
    const missing = allPersonas
      .map((persona) => persona.passwordVariable)
      .filter((name) => (process.env[name] ?? "") === "");
    if (missing.length > 0) {
      throw new Error(
        `E2E_BASE_URL is set, so the tests sign in with the passwords of that environment. Set ${missing.join(", ")}.`,
      );
    }
    log(
      `testing ${environment.baseUrl} (E2E_BASE_URL); waiting until it is ready`,
    );
    await waitUntilReady({
      baseUrl: environment.baseUrl,
      timeoutSeconds: environment.startupTimeoutSeconds,
      log,
    });
    return undefined;
  }

  const started = Date.now();
  const extraArguments = (process.env.E2E_APPHOST_ARGS ?? "")
    .split(/\s+/)
    .filter((argument) => argument !== "");
  log(`starting the AppHost (${environment.buildConfiguration})`);
  const appHost = startAppHost({
    baseUrl: environment.baseUrl,
    configuration: environment.buildConfiguration,
    extraArguments,
  });
  log(
    `AppHost log: ${appHost.logFile}; Aspire log after the run: ${appHost.aspireLogFile}`,
  );

  try {
    await waitUntilReady({
      baseUrl: environment.baseUrl,
      timeoutSeconds: environment.startupTimeoutSeconds,
      isAlive: () => appHost.isRunning(),
      log,
    });
  } catch (error) {
    const message = error instanceof Error ? error.message : String(error);
    // Every container's log, not only the emulator's and its SQL Server's (#276).
    await appHost.stop({ allContainerLogs: true });
    throw new Error(
      `${message}\n\nThe last lines of the AppHost's log (results/ has all of it):\n${appHostLogTail(appHost)}` +
        `\n\n${messagingLogTail(appHost)}`,
      { cause: error },
    );
  }
  log(
    `the AppHost is ready after ${String(Math.round((Date.now() - started) / 1000))} s`,
  );
  appHost.recordResourceUsage("ready");

  // The workers start after the global setup and inherit its environment: that is how the tests learn the passwords.
  Object.assign(process.env, appHost.testEnvironment);

  return async () => {
    const stopping = Date.now();
    log("stopping the AppHost");
    await appHost.stop();
    log(
      `the AppHost and its containers are gone after ${String(Math.round((Date.now() - stopping) / 1000))} s`,
    );
  };
}
