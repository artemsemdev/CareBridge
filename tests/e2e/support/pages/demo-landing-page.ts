import { expect } from "@playwright/test";
import type { Locator, Page, PlaywrightWorkerArgs } from "@playwright/test";
import type { AxeScanner } from "../axe.ts";
import { environment, isLoopback } from "../environment.ts";
import type { Persona } from "../personas.ts";

/**
 * The demo's signed-out landing page (src/Frontend/src/shared/demo/PersonaLanding.tsx, #100): one card per persona with
 * a one-click sign-in, which the BFF offers only with its demo sign-in on (`Bff:DemoSignIn:Enabled`, set by the AppHost
 * in run mode). Locators use roles and accessible names; every method that waits for the page runs the axe check on it.
 */
export class DemoLandingPage {
  readonly page: Page;
  readonly main: Locator;
  readonly heading: Locator;
  readonly personas: Locator;
  readonly syntheticDataNotice: Locator;
  private readonly axe: AxeScanner;

  constructor(page: Page, axe: AxeScanner) {
    this.page = page;
    this.axe = axe;
    this.main = page.getByRole("main");
    this.heading = this.main.getByRole("heading", {
      level: 1,
      name: "Explore CareBridge",
    });
    this.personas = this.main.getByRole("list", { name: "Demo personas" });
    this.syntheticDataNotice = page.getByRole("region", {
      name: "Synthetic data notice",
    });
  }

  /**
   * Whether the environment's BFF has the demo sign-in on: `GET /bff/demo/personas` exists only then (a deployed
   * environment, or an AppHost run with `--AppHost:DemoSignIn=false`, answers 401).
   */
  static async isOffered(
    playwright: PlaywrightWorkerArgs["playwright"],
  ): Promise<boolean> {
    const request = await playwright.request.newContext({
      baseURL: environment.baseUrl,
      // Node.js does not trust the development certificate; on loopback only, as in the seed API client.
      ignoreHTTPSErrors: isLoopback(environment.baseUrl),
    });
    try {
      const response = await request.get("/bff/demo/personas", {
        headers: { "X-CSRF": "1" },
      });
      return response.ok();
    } finally {
      await request.dispose();
    }
  }

  /** The persona's card: its heading, role and one-click sign-in. */
  card(persona: Persona): Locator {
    return this.personas.getByRole("listitem").filter({
      has: this.page.getByRole("heading", {
        level: 2,
        name: persona.displayName,
        exact: true,
      }),
    });
  }

  /** The landing page at `/`, signed out: the four personas' cards and the synthetic-data notice. Then the axe check. */
  async expectVisible(personas: readonly Persona[]): Promise<void> {
    await expect(this.page).toHaveURL((url) => url.pathname === "/");
    await expect(this.heading).toBeVisible();
    await expect(this.main).toContainText("You are not signed in");
    for (const persona of personas) {
      await expect(this.card(persona)).toContainText(persona.roleLabel);
      await expect(
        this.card(persona).getByRole("heading", { name: "Try this" }),
      ).toBeVisible();
    }
    await expect(this.syntheticDataNotice).toContainText(
      "Synthetic data — not a medical device",
    );
    await this.axe.check(this.page);
  }

  /** Signs the persona in with one click: the BFF fills in the identity provider's form, the browser follows its callback. */
  async signInAs(persona: Persona): Promise<void> {
    await this.card(persona)
      .getByRole("button", { name: `Sign in as ${persona.displayName}` })
      .click();
  }
}
