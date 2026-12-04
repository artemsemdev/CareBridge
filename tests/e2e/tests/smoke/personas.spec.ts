import { test } from "../../support/fixtures.ts";
import { checkScreenAccess, signInFromHome } from "../../support/flows.ts";
import { allPersonas, screen } from "../../support/personas.ts";

// ADR-018 §5: each persona signs in through the identity provider's real login page (Keycloak, or Entra
// External ID in Azure), sees the navigation its role allows, is
// denied a screen its role does not grant, and signs out. One test per persona, in a fresh browser: the sign-out ends
// the session, so the setup project's saved sessions are not used here.
for (const persona of allPersonas) {
  test.describe(persona.displayName, () => {
    test(
      "signs in, sees its navigation, is denied what its role lacks and signs out",
      { tag: "@smoke" },
      async ({ page, shell, login }) => {
        await test.step("signs in through the identity provider's login page", async () => {
          await signInFromHome(shell, login, persona);
        });

        await test.step("the shell shows the persona's name and exactly its navigation", async () => {
          await shell.expectSignedInAs(persona);
          await shell.expectNavigation(persona.navigation);
        });

        await test.step("a screen the role does not grant shows the 403 page", async () => {
          await checkScreenAccess(shell, persona);
        });

        await test.step("signing out ends the session", async () => {
          await shell.page.goto("/");
          await shell.expectScreen(persona.landing, persona);
          await shell.signOut(persona);
          // A guarded screen now needs a new sign-in: the identity provider's session has ended too, so its login
          // form appears instead of an automatic sign-in.
          await page.goto(screen("Inbox").href);
          await login.expectVisible();
        });
      },
    );
  });
}
