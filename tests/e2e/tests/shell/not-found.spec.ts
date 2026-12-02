import { expect, test } from "../../support/fixtures.ts";
import { screen } from "../../support/personas.ts";

test.describe("an address no route matches", () => {
  test.use({ persona: "cora" });

  test("shows the 404 page in the shell, with a way back home", async ({
    page,
    shell,
    signedInAs,
  }) => {
    const missing = "/no-such-page/42";

    const response = await page.goto(missing);
    // The BFF serves the SPA for every path without a file extension; the SPA, not the server, decides what is missing.
    expect(response?.status()).toBe(200);
    await shell.expectNotFound(missing);
    await shell.expectNavigation(signedInAs.navigation);

    await shell.main.getByRole("link", { name: "Go to Home" }).click();
    await shell.expectScreen(screen("Home"), signedInAs);
  });
});
