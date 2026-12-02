import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";

/**
 * The identity provider's login page: Keycloak's form for the CareBridge realm (ADR-018 §2). The tests sign in
 * through it as a person would, never through a token endpoint. With Entra External ID (#60) this page object is the
 * one thing that changes.
 */
export class KeycloakLoginPage {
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

  /** Fills in and submits the form. The identity provider then redirects back to the BFF. */
  async signIn(userName: string, password: string): Promise<void> {
    await this.expectVisible();
    await this.userName.fill(userName);
    await this.password.fill(password);
    await this.submit.click();
  }
}
