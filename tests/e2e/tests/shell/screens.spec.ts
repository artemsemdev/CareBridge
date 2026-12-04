import { test } from "../../support/fixtures.ts";
import { allPersonas, screen, screenShown } from "../../support/personas.ts";

// Every screen a persona's navigation offers opens from the navigation and from its address, renders in the shell and
// passes the axe check. Starts from the session the setup project saved. Home (`/`) shows the persona's landing screen:
// Omar's is the dashboard (#87).
for (const persona of allPersonas) {
  test.describe(persona.displayName, () => {
    test.use({ persona: persona.key });

    test("opens every screen of its navigation, from the link and from the address", async ({
      page,
      shell,
    }) => {
      // Each screen is opened twice (link and reload) and scanned with axe each time; the walk grows with the
      // navigation (the dashboard and the audit log added screens, #87 and #88), so the time does too.
      test.setTimeout(20_000 * (persona.navigation.length + 1));
      await page.goto("/");
      await shell.expectScreen(persona.landing, persona);
      await shell.expectNavigation(persona.navigation);

      for (const label of persona.navigation) {
        await test.step(label, async () => {
          const shown = screenShown(screen(label), persona);
          await shell.openFromNavigation(screen(label));
          await shell.expectScreen(shown, persona);
          // A reload is a full page load of the same address: the BFF serves index.html for the client-side route.
          await page.reload();
          await shell.expectScreen(shown, persona);
        });
      }
    });
  });
}
