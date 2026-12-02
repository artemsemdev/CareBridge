import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import { passwordOf } from "../personas.ts";
import type { Persona } from "../personas.ts";
import type { LoginPage } from "./login-page.ts";

/**
 * The sign-in pages of Microsoft Entra External ID (`<tenant>.ciamlogin.com`): the identity provider of a deployed
 * environment (ADR-018 §2, #60). The user flow from infra/entra/setup-entra.ps1 signs in with e-mail and password in two
 * steps: the e-mail address, "Next", then the password and "Sign in". The locators use roles and accessible names, as
 * elsewhere (test strategy §5.2).
 *
 * Not yet run against a real tenant (#59 was built without one): if Entra's hosted pages name a field or button
 * differently, this page object is the one place to change.
 */
export class EntraLoginPage implements LoginPage {
  readonly page: Page;
  readonly email: Locator;
  readonly next: Locator;
  readonly password: Locator;
  readonly submit: Locator;

  constructor(page: Page) {
    this.page = page;
    this.email = page.getByRole("textbox", { name: /email/i });
    this.next = page.getByRole("button", { name: /^next$/i });
    // A password field has no ARIA role; it is found by its label.
    this.password = page.getByLabel(/^password$/i);
    this.submit = page.getByRole("button", { name: /^sign in$/i });
  }

  /** The browser shows the tenant's sign-in page, asking for the e-mail address. */
  async expectVisible(): Promise<void> {
    // Anchored to the scheme and host, so another host cannot match by containing the domain in its path.
    await expect(this.page).toHaveURL(
      /^https:\/\/[a-z0-9-]+\.ciamlogin\.com\//,
    );
    await expect(this.email).toBeVisible();
  }

  /** Signs in with the persona's e-mail address, then its password. */
  async signIn(persona: Persona): Promise<void> {
    await this.expectVisible();
    await this.email.fill(persona.email);
    await this.next.click();
    await expect(this.password).toBeVisible();
    await this.password.fill(passwordOf(persona));
    await this.submit.click();
  }
}
