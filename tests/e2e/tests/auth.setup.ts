import { test as setup } from "../support/fixtures.ts";
import { signInFromHome } from "../support/flows.ts";
import { allPersonas, storageStatePath } from "../support/personas.ts";

// The "setup" project (playwright.config.ts): signs each persona in once through the real Keycloak form and saves the
// session (cookies of the BFF and of Keycloak) to .auth/<persona>.json. Tests that start signed in use it through
// `test.use({ persona })`. A test that ends its session (sign-out, expiry) signs in on its own instead, so that it
// never ends the shared one.
for (const persona of allPersonas) {
  setup(
    `sign in as ${persona.displayName}`,
    async ({ page, shell, keycloak }) => {
      await signInFromHome(shell, keycloak, persona);
      await page.context().storageState({ path: storageStatePath(persona) });
    },
  );
}
