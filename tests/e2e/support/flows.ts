import { expect } from "@playwright/test";
import type { AppShell } from "./pages/app-shell.ts";
import type { LoginPage } from "./pages/login-page.ts";
import { screen, screens } from "./personas.ts";
import type { Persona } from "./personas.ts";

/**
 * Signs the persona in the way a person does: the signed-out home page, its "Sign in" button, the BFF's /bff/login,
 * the identity provider's sign-in form, and back to `/`, signed in, which shows the persona's landing screen (Home, or
 * the operations manager's dashboard).
 */
export async function signInFromHome(
  shell: AppShell,
  login: LoginPage,
  persona: Persona,
): Promise<void> {
  await shell.page.goto("/");
  await shell.expectSignedOut();
  await shell.signInButton.click();
  await login.signIn(persona);
  await shell.expectScreen(persona.landing, persona);
}

/**
 * The persona's access rules on screens it may not see in the navigation: a screen its role does not grant shows the
 * 403 page at its own address. A role that grants every screen (Omar's) opens the screens the other roles are denied.
 */
export async function checkScreenAccess(
  shell: AppShell,
  persona: Persona,
): Promise<void> {
  if (persona.forbidden !== null) {
    await shell.page.goto(persona.forbidden.href);
    await shell.expectForbidden(persona.forbidden);
    // The navigation still offers only the permitted screens: the 403 page is reached by address, never by a link.
    await shell.expectNavigation(persona.navigation);
    return;
  }
  const deniedToOthers = screens.filter(
    (candidate) => !persona.navigation.includes(candidate.label),
  );
  expect(
    deniedToOthers,
    `${persona.displayName}'s role should grant every screen`,
  ).toEqual([]);
  for (const label of ["Audit log", "Configuration"]) {
    await shell.page.goto(screen(label).href);
    await shell.expectScreen(screen(label), persona);
  }
}
