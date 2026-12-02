import { existsSync } from "node:fs";
import { test as base, expect } from "@playwright/test";
import { AxeScanner } from "./axe.ts";
import { environment, isLoopback } from "./environment.ts";
import { AppShell } from "./pages/app-shell.ts";
import { loginPageFor } from "./pages/login-page.ts";
import type { LoginPage } from "./pages/login-page.ts";
import { personas, storageStatePath } from "./personas.ts";
import type { Persona, PersonaKey } from "./personas.ts";
import { createSeed } from "./seed.ts";
import type { Seed } from "./seed.ts";

export interface E2eOptions {
  /**
   * Run the test signed in as this persona: the context starts with the session the setup project saved
   * (tests/auth.setup.ts). Leave it unset for an anonymous browser, for example to sign in through the form.
   * `test.use({ persona: "cora" })`.
   */
  persona: PersonaKey | undefined;
}

export interface E2eFixtures {
  /** The accessibility check the page objects run on every page they wait for (support/axe.ts). */
  axe: AxeScanner;
  /** The SPA's shell on `page`. */
  shell: AppShell;
  /** The identity provider's sign-in form on `page`: Keycloak or Entra External ID (`E2E_IDENTITY_PROVIDER`). */
  login: LoginPage;
  /** The persona of `test.use({ persona })`; the test fails if none is set. */
  signedInAs: Persona;
  /** Test data seeding through the BFF as the persona (support/seed.ts). Needs `test.use({ persona })`. */
  seed: Seed;
}

export const test = base.extend<E2eOptions & E2eFixtures>({
  persona: [undefined, { option: true }],

  storageState: async ({ persona, storageState }, use) => {
    if (persona === undefined) {
      await use(storageState);
      return;
    }
    const saved = storageStatePath(personas[persona]);
    if (!existsSync(saved)) {
      throw new Error(
        `${saved} does not exist: the "setup" project saves it. Run the test without --no-deps, and keep @smoke tests ` +
          "free of saved sessions (pnpm test:smoke skips the setup project).",
      );
    }
    await use(saved);
  },

  axe: async ({}, use, testInfo) => {
    await use(new AxeScanner(testInfo, environment.baseUrl));
  },

  shell: async ({ page, axe }, use) => {
    await use(new AppShell(page, axe));
  },

  login: async ({ page }, use) => {
    await use(loginPageFor(page));
  },

  signedInAs: async ({ persona }, use) => {
    if (persona === undefined) {
      throw new Error(
        'This test needs a persona: test.use({ persona: "cora" }).',
      );
    }
    await use(personas[persona]);
  },

  seed: async ({ playwright, signedInAs }, use) => {
    const api = await playwright.request.newContext({
      baseURL: environment.baseUrl,
      storageState: storageStatePath(signedInAs),
      extraHTTPHeaders: { "X-CSRF": "1" },
      // Node.js does not trust the development certificate; on loopback only, as in the readiness probe.
      ignoreHTTPSErrors: isLoopback(environment.baseUrl),
    });
    const { seed, dispose } = createSeed(api);
    await use(seed);
    await dispose();
  },
});

export { expect };
