import type { Page } from "@playwright/test";
import { environment } from "../environment.ts";
import type { Persona } from "../personas.ts";
import { EntraLoginPage } from "./entra-login-page.ts";
import { KeycloakLoginPage } from "./keycloak-login-page.ts";

/**
 * The identity provider's sign-in form, whichever provider the environment uses (`E2E_IDENTITY_PROVIDER`): Keycloak
 * when the AppHost runs, Microsoft Entra External ID in Azure (ADR-018 §2, #60). The tests sign in through it as a
 * person would, never through a token endpoint.
 */
export interface LoginPage {
  /** The browser shows the identity provider's sign-in form. */
  expectVisible(): Promise<void>;
  /** Fills in and submits the form with the persona's sign-in name and password; the provider then redirects back to the BFF. */
  signIn(persona: Persona): Promise<void>;
}

/** The sign-in form of the identity provider the tests run against. */
export function loginPageFor(page: Page): LoginPage {
  return environment.identityProvider === "entra"
    ? new EntraLoginPage(page)
    : new KeycloakLoginPage(page);
}
