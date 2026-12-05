import { expect, test } from "../../support/fixtures.ts";
import { DemoLandingPage } from "../../support/pages/demo-landing-page.ts";
import { ProductTour } from "../../support/pages/product-tour.ts";
import { allPersonas, personas } from "../../support/personas.ts";

// The demo experience (#100): the persona landing page with its one-click sign-in, the product tour and the persona
// switcher, against the real BFF and Keycloak. The one-click sign-in exists only with the BFF's demo sign-in on (the
// AppHost turns it on in run mode); against an environment without it (a deployment, `--AppHost:DemoSignIn=false`),
// these tests are skipped. Each test signs in itself in a fresh browser: a switch ends the session, so the setup
// project's saved sessions are not used here.

const { cora, drLee } = personas;

test.describe("the demo experience", () => {
  test.beforeEach(async ({ playwright }) => {
    test.skip(
      !(await DemoLandingPage.isOffered(playwright)),
      "The BFF's demo sign-in is off in this environment.",
    );
  });

  test(
    "signs a persona in with one click and tours the app, which can be dismissed and restarted",
    { tag: "@smoke" },
    async ({ page, shell, axe }) => {
      const landing = new DemoLandingPage(page, axe);
      const tour = new ProductTour(page, axe);

      await test.step("the landing page offers the four personas", async () => {
        await page.goto("/");
        await landing.expectVisible(allPersonas);
      });

      await test.step("one click signs Cora in through Keycloak, and the tour starts", async () => {
        await landing.signInAs(cora);
        await shell.expectScreen(cora.landing, cora);
        await tour.expectStep("Welcome, Cora", 1, 7);
        await tour.expectFocusOnNext();
      });

      await test.step("the tour moves on with the button and the arrow keys", async () => {
        await tour.next();
        await tour.expectStep("Cases: your caseload", 2, 7);
        await page.keyboard.press("ArrowRight");
        await tour.expectStep("Alerts, as they happen", 3, 7);
      });

      await test.step("Escape dismisses it, and it does not come back on a reload", async () => {
        await tour.dismissWithEscape();
        await tour.expectClosed();
        await page.reload();
        await shell.expectScreen(cora.landing, cora);
        await tour.expectClosed();
      });

      await test.step("the user menu restarts it with the focus in the tour; the keyboard walks it to Finish", async () => {
        await tour.startFromUserMenu(cora);
        await tour.expectStep("Welcome, Cora", 1, 7);
        await tour.expectFocusOnNext();
        for (let step = 2; step <= 7; step += 1) {
          await page.keyboard.press("ArrowRight");
          await expect(tour.dialog).toContainText(`Step ${String(step)} of 7`);
        }
        await tour.expectStep("Switch persona, or replay this tour", 7, 7);
        await tour.finish();
        await tour.expectClosed();
      });
    },
  );

  test("switches from Cora to Dr. Lee from the user menu", async ({
    page,
    shell,
    axe,
  }) => {
    const landing = new DemoLandingPage(page, axe);
    const tour = new ProductTour(page, axe);

    await test.step("Cora signs in with one click", async () => {
      await page.goto("/");
      await landing.expectVisible(allPersonas);
      await landing.signInAs(cora);
      await shell.expectScreen(cora.landing, cora);
      await tour.dismissWithEscape();
      await tour.expectClosed();
    });

    await test.step("the switcher signs her out and Dr. Lee in, with his own navigation and tour", async () => {
      await shell.switchPersona(cora, drLee);
      await shell.expectScreen(drLee.landing, drLee);
      await shell.expectNavigation(drLee.navigation);
      await tour.expectStep("Welcome, Dr. Lee", 1, 6);
      await tour.dismissWithEscape();
      await tour.expectClosed();
    });

    await test.step("signing Dr. Lee out comes back to the landing page", async () => {
      await shell.signOut(drLee);
      await expect(landing.heading).toBeVisible();
    });
  });
});
