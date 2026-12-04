/**
 * Where the tests run and what they may expect there, from environment variables (README.md, "Environment variables").
 * Read by the Playwright configuration, the global setup and the tests; the configuration is evaluated again in every
 * worker, so nothing here may be random.
 */

function flag(name: string, fallback: boolean): boolean {
  const value = process.env[name]?.trim().toLowerCase();
  if (value === undefined || value === "") {
    return fallback;
  }
  return value === "1" || value === "true" || value === "yes";
}

function text(name: string, fallback: string): string {
  const value = process.env[name]?.trim();
  return value === undefined || value === "" ? fallback : value;
}

function positiveInteger(name: string, fallback: number): number {
  const value = process.env[name];
  if (value === undefined || value.trim() === "") {
    return fallback;
  }
  const parsed = Number.parseInt(value, 10);
  if (!Number.isFinite(parsed) || parsed <= 0) {
    throw new Error(`${name} must be a positive integer, not "${value}".`);
  }
  return parsed;
}

/** The BFF URL the AppHost uses (AppHost:BffUrl, src/AppHost/CareBridge.AppHost/appsettings.json). */
export const defaultBaseUrl = "https://localhost:7100";

const externalBaseUrl = text("E2E_BASE_URL", "");

/** The identity providers the tests can sign in through (support/pages/login-page.ts). */
export type IdentityProvider = "keycloak" | "entra";

function identityProvider(): IdentityProvider {
  const value = text("E2E_IDENTITY_PROVIDER", "keycloak").toLowerCase();
  if (value !== "keycloak" && value !== "entra") {
    throw new Error(
      `E2E_IDENTITY_PROVIDER must be keycloak or entra, not "${value}".`,
    );
  }
  return value;
}

export const environment = {
  /**
   * The BFF's origin, where the browser opens the app. `E2E_BASE_URL` points the tests at a running environment (an
   * `aspire run` started by hand, or a deployment, #59); without it, the global setup starts the AppHost.
   */
  baseUrl: (externalBaseUrl === "" ? defaultBaseUrl : externalBaseUrl).replace(
    /\/+$/,
    "",
  ),

  /** True when the global setup starts and stops the AppHost; false with `E2E_BASE_URL`. */
  managesAppHost: externalBaseUrl === "",

  /**
   * Whether the legacy v0.6 stack runs behind the BFF (`/legacy/`). The global setup sets it from `E2E_LEGACY` (default
   * false: the smoke run starts the v2 stack only). Against an external environment, set it to what runs there.
   */
  legacy: flag("E2E_LEGACY", false),

  /**
   * The identity provider whose sign-in form the tests fill in: Keycloak (the AppHost, default) or Microsoft Entra
   * External ID (a deployed environment, #59 and #60). With `entra`, the personas sign in with their e-mail addresses.
   */
  identityProvider: identityProvider(),

  /**
   * Lets the browser accept an untrusted certificate. Off by default: trust the ASP.NET Core development certificate
   * instead (`dotnet dev-certs https --trust`, README.md). Node.js requests to a loopback address (the readiness probe,
   * the seed API client) always accept it, as the AppHost smoke test does.
   */
  ignoreHttpsErrors: flag("E2E_IGNORE_HTTPS_ERRORS", false),

  /** How long the global setup waits for the AppHost to answer, in seconds. Image pulls on a cold machine take longest. */
  startupTimeoutSeconds: positiveInteger("E2E_STARTUP_TIMEOUT_SECONDS", 600),

  /** The build configuration of the AppHost to run (`Configuration` for `dotnet run --no-build`, support/apphost.ts). */
  buildConfiguration: text("E2E_BUILD_CONFIGURATION", "Debug"),

  /**
   * Whether timing tests hold the product's budgets (the dashboard's p95 under 1.5 s, #87). Off by default: the E2E
   * stack serves the SPA from the Vite dev server, unbundled, beside every container on one machine, so a shared CI
   * runner measures the runner more than the app. Turn it on with `E2E_ENFORCE_PERF_BUDGET=true` on a quiet machine or
   * against a deployed environment; without it the tests still record the timings and fail only on a gross regression.
   */
  enforcePerfBudget: flag("E2E_ENFORCE_PERF_BUDGET", false),

  /** True on CI (GitHub Actions sets CI=true). */
  isCi: flag("CI", false),
} as const;

/** True when the URL's host is the local machine, where a self-signed development certificate is expected. */
export function isLoopback(url: string): boolean {
  const { hostname } = new URL(url);
  return (
    hostname === "localhost" || hostname === "127.0.0.1" || hostname === "[::1]"
  );
}
