import { expect } from "@playwright/test";
import type { Locator, Page } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";
import type { Persona, Screen } from "../personas.ts";

/**
 * The SPA's shell (src/Frontend/src/shared/layout/AppShell.tsx): the header with the user menu, the "Main" navigation
 * and the page in the main landmark, plus the route-level pages (403, 404). Locators use roles and accessible names
 * (test strategy §5.2). Every `expect…` method that waits for a page to render also runs the axe check on it.
 */
export class AppShell {
  readonly page: Page;
  readonly navigation: Locator;
  readonly main: Locator;
  readonly heading: Locator;
  readonly signInButton: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.navigation = page.getByRole("navigation", { name: "Main" });
    this.main = page.getByRole("main");
    this.heading = this.main.getByRole("heading", { level: 1 });
    this.signInButton = page
      .getByRole("banner")
      .getByRole("button", { name: "Sign in" });
  }

  /** The user menu's button; its accessible name is the user's name and role ("Cora Care coordinator"). */
  userMenu(persona: Persona): Locator {
    return this.page.getByRole("banner").getByRole("button", {
      name: `${persona.displayName} ${persona.roleLabel}`,
    });
  }

  /** The heading a screen shows: Home welcomes the user by name, every other screen is titled by its label. */
  static headingOf(screen: Screen, persona: Persona): string {
    return screen.href === "/"
      ? `Welcome, ${persona.displayName}`
      : screen.label;
  }

  /** The shell shows the persona as signed in: its name and role in the user menu. */
  async expectSignedInAs(persona: Persona): Promise<void> {
    await expect(this.userMenu(persona)).toBeVisible();
  }

  /**
   * A navigation link's name: the label, then the item's counter if it has one ("Alerts (3 open, 1 critical)"). Other
   * tests' data (an alert a reading raised) may give an item a counter at any time.
   */
  static linkName(label: string): RegExp {
    return new RegExp(
      `^${label.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}( \\(.+\\))?$`,
    );
  }

  /** The navigation shows exactly these items, in this order (with any counter). */
  async expectNavigation(labels: readonly string[]): Promise<void> {
    await expect(this.navigation.getByRole("link")).toHaveText(
      labels.map((label) => AppShell.linkName(label)),
    );
  }

  /** The screen has rendered for the persona: its address, its heading and the user menu. Then the axe check. */
  async expectScreen(screen: Screen, persona: Persona): Promise<void> {
    await expect(this.page).toHaveURL((url) => url.pathname === screen.href);
    await expect(this.heading).toHaveText(AppShell.headingOf(screen, persona));
    await this.expectSignedInAs(persona);
    await this.axe.check(this.page);
  }

  /** Follows the screen's link in the navigation (a router navigation, no page load). */
  async openFromNavigation(screen: Screen): Promise<void> {
    await this.navigation
      .getByRole("link", { name: AppShell.linkName(screen.label) })
      .click();
  }

  /** The 403 page in the shell, at the screen's own address (src/Frontend/src/app/routing/ForbiddenPage.tsx). */
  async expectForbidden(screen: Screen): Promise<void> {
    await expect(this.page).toHaveURL((url) => url.pathname === screen.href);
    await expect(this.heading).toHaveText(
      "You do not have access to this page",
    );
    await expect(this.main).toContainText(
      `Your role does not include ${screen.label}.`,
    );
    await expect(this.main).toContainText("(Error 403)");
    await this.axe.check(this.page);
  }

  /** The 404 page in the shell (src/Frontend/src/app/routing/NotFoundPage.tsx). */
  async expectNotFound(path: string): Promise<void> {
    await expect(this.heading).toHaveText("Page not found");
    await expect(this.main).toContainText(`There is no page at ${path}.`);
    await expect(this.main).toContainText("(Error 404)");
    await this.axe.check(this.page);
  }

  /**
   * The signed-out home page: no navigation, a "Sign in" button (src/Frontend/src/app/HomePage.tsx, or the demo's
   * persona landing page, src/Frontend/src/shared/demo/PersonaLanding.tsx, when the BFF's demo sign-in is on).
   */
  async expectSignedOut(): Promise<void> {
    await expect(this.main).toContainText("You are not signed in");
    await expect(this.signInButton).toBeVisible();
    await expect(this.navigation).toBeHidden();
    await this.axe.check(this.page);
  }

  /**
   * The demo's persona switcher (#100): the user menu's "Switch persona" group offers the other personas; picking one
   * signs out (the BFF's logout and the identity provider's) and the landing page signs the other persona in with one
   * click. Only with the BFF's demo sign-in on.
   */
  async switchPersona(from: Persona, to: Persona): Promise<void> {
    await this.userMenu(from).click();
    await this.page
      .getByRole("group", { name: "Switch persona" })
      .getByRole("menuitem", { name: `${to.displayName} (${to.roleLabel})` })
      .click();
  }

  /**
   * Signs out from the user menu: the SPA posts to /bff/logout, then follows the identity provider's logout and comes
   * back to the signed-out home page.
   */
  async signOut(persona: Persona): Promise<void> {
    await this.userMenu(persona).click();
    await this.page.getByRole("menuitem", { name: "Sign out" }).click();
    await expect(this.page).toHaveURL((url) => url.pathname === "/");
    await this.expectSignedOut();
  }
}
