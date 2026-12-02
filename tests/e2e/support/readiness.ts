import { request } from "@playwright/test";
import type { APIRequestContext } from "@playwright/test";
import { setTimeout as delay } from "node:timers/promises";
import { isLoopback } from "./environment.ts";

/**
 * Waits until the environment can serve a sign-in, checked the way a browser would use it, through the BFF only:
 *
 * 1. the BFF is live (`/health/live`) and ready (`/health/ready`: its database);
 * 2. the SPA is served (`/` is HTML, from the Vite dev server in Aspire or from wwwroot when deployed);
 * 3. `/bff/login` redirects to the identity provider, and its login page loads (Keycloak has imported the realm);
 * 4. with the legacy stack, `/legacy/` serves the legacy SPA.
 *
 * Each check is retried until it passes or the deadline passes; the error names the check that did not pass.
 */
export interface ReadinessOptions {
  baseUrl: string;
  legacy: boolean;
  timeoutSeconds: number;
  /** Stops waiting early when it returns false (the AppHost process has exited). */
  isAlive?: () => boolean;
  /** Called with a short status line while waiting. */
  log?: (message: string) => void;
}

interface Check {
  name: string;
  run: (api: APIRequestContext) => Promise<string | null>;
}

async function expectStatus(
  api: APIRequestContext,
  url: string,
  status: number,
): Promise<string | null> {
  const response = await api.get(url, { maxRedirects: 0 });
  return response.status() === status
    ? null
    : `GET ${url} answered ${String(response.status())}, expected ${String(status)}`;
}

function checks(options: ReadinessOptions): Check[] {
  const list: Check[] = [
    {
      name: "BFF live",
      run: (api) => expectStatus(api, "/health/live", 200),
    },
    {
      name: "BFF ready",
      run: (api) => expectStatus(api, "/health/ready", 200),
    },
    {
      name: "SPA served",
      run: async (api) => {
        const response = await api.get("/", { maxRedirects: 0 });
        const body = await response.text();
        return response.status() === 200 && body.includes('id="root"')
          ? null
          : `GET / answered ${String(response.status())} without the SPA's index.html`;
      },
    },
    {
      name: "identity provider",
      run: async (api) => {
        const login = await api.get("/bff/login?returnUrl=%2F", {
          maxRedirects: 0,
        });
        const location = login.headers().location;
        if (login.status() !== 302 || location === undefined) {
          return `GET /bff/login answered ${String(login.status())}, expected a redirect to the identity provider`;
        }
        const page = await api.get(location, { maxRedirects: 5 });
        return page.ok()
          ? null
          : `The identity provider's login page answered ${String(page.status())}`;
      },
    },
  ];
  if (options.legacy) {
    list.push({
      name: "legacy SPA",
      run: async (api) => {
        const response = await api.get("/legacy/", { maxRedirects: 0 });
        return response.status() === 200
          ? null
          : `GET /legacy/ answered ${String(response.status())}`;
      },
    });
  }
  return list;
}

export async function waitUntilReady(options: ReadinessOptions): Promise<void> {
  const deadline = Date.now() + options.timeoutSeconds * 1000;
  // A fresh context per attempt: no cookies carried over between checks. The development certificate is accepted on
  // loopback addresses only; a deployed environment must present a valid certificate.
  const newContext = () =>
    request.newContext({
      baseURL: options.baseUrl,
      ignoreHTTPSErrors: isLoopback(options.baseUrl),
      timeout: 15_000,
    });

  for (const check of checks(options)) {
    let lastProblem = "not checked yet";
    let lastLog = 0;
    for (;;) {
      if (options.isAlive !== undefined && !options.isAlive()) {
        throw new Error(
          `The AppHost exited while waiting for: ${check.name} (${lastProblem}).`,
        );
      }
      const api = await newContext();
      try {
        const problem = await check.run(api);
        if (problem === null) {
          options.log?.(`ready: ${check.name}`);
          break;
        }
        lastProblem = problem;
      } catch (error) {
        lastProblem =
          error instanceof Error
            ? (error.message.split("\n")[0] ?? "")
            : String(error);
      } finally {
        await api.dispose();
      }
      if (Date.now() > deadline) {
        throw new Error(
          `${options.baseUrl} was not ready within ${String(options.timeoutSeconds)} s. Waiting for: ${check.name}. ` +
            `Last result: ${lastProblem}`,
        );
      }
      if (Date.now() - lastLog > 30_000) {
        options.log?.(`waiting for ${check.name}: ${lastProblem}`);
        lastLog = Date.now();
      }
      await delay(2_000);
    }
  }
}
