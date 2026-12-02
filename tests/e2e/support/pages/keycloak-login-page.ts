import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import { passwordOf } from "../personas.ts";
import type { Persona } from "../personas.ts";
import type { LoginPage } from "./login-page.ts";

/** Keycloak's login form for the CareBridge realm (ADR-018 §2): the identity provider when the AppHost runs. */
export class KeycloakLoginPage implements LoginPage {
  readonly page: Page;
  readonly userName: Locator;
  readonly password: Locator;
  readonly submit: Locator;

  constructor(page: Page) {
    this.page = page;
    this.userName = page.getByRole("textbox", { name: "Username or email" });
    // A password field has no ARIA role; it is found by its label.
    this.password = page.getByLabel("Password", { exact: true });
    this.submit = page.getByRole("button", { name: "Sign In" });
  }

  /** The browser shows the realm's login form. */
  async expectVisible(): Promise<void> {
    await expect(this.page).toHaveURL(/\/realms\/carebridge\//);
    await expect(this.userName).toBeVisible();
    await expect(this.password).toBeVisible();
  }

  /** Fills in and submits the form with the persona's Keycloak user name. */
  async signIn(persona: Persona): Promise<void> {
    await this.expectVisible();
    await this.userName.fill(persona.userName);
    await this.password.fill(passwordOf(persona));
    await this.submit.click();
  }
}
