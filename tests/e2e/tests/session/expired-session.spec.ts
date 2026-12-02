import { environment } from "../../support/environment.ts";
import { expect, test } from "../../support/fixtures.ts";
import { signInFromHome } from "../../support/flows.ts";
import { AppShell } from "../../support/pages/app-shell.ts";
import { passwordOf, personas, screen } from "../../support/personas.ts";

/** The BFF's session cookie (src/Bff/CareBridge.Bff/README.md, "Session"). */
const sessionCookie = "__Host-carebridge-session";

// A session that ends while the app is open: the next page load finds no session (/bff/user answers 401), and the
// route's guard starts a new sign-in that returns to the same address (src/Frontend/README.md, "Session, sign-in and
// sign-out"). Each test signs in on its own, because it ends its session. The screens do not call an API yet, so the
// session is checked on a page load; once they do (M3), a 401 from an API call starts the same sign-in (#90).
test.describe("a session that ends while the app is open", () => {
  test("signed out in another browser: the next page load asks for the password again and returns to the page", async ({
    browser,
    page,
    shell,
    keycloak,
    axe,
  }) => {
    const persona = personas.drLee;
    const address = "/cases?status=monitoring";
    await signInFromHome(shell, keycloak, persona);
    await page.goto(address);
    await shell.expectScreen(screen("Cases"), persona);

    // A second browser with a copy of this session signs out: the BFF deletes the session on the server and Keycloak
    // ends its own. This browser still holds the BFF's cookie, which no longer names a session.
    const other = await browser.newContext({
      storageState: await page.context().storageState(),
      ignoreHTTPSErrors: environment.ignoreHttpsErrors,
    });
    const otherShell = new AppShell(await other.newPage(), axe);
    await otherShell.page.goto("/");
    await otherShell.expectScreen(screen("Home"), persona);
    await otherShell.signOut(persona);
    await other.close();

    const signInStarted = page.waitForRequest(
      (request) => new URL(request.url()).pathname === "/bff/login",
    );
    await page.reload();
    expect(
      new URL((await signInStarted).url()).searchParams.get("returnUrl"),
    ).toBe(address);
    await keycloak.signIn(persona.userName, passwordOf(persona));
    await expect(page).toHaveURL(`${environment.baseUrl}${address}`);
    await shell.expectScreen(screen("Cases"), persona);
  });

  test("its cookie deleted: the next page load signs in again through the identity provider's session", async ({
    page,
    shell,
    keycloak,
  }) => {
    const persona = personas.omar;
    const address = "/insights";
    await signInFromHome(shell, keycloak, persona);
    await page.goto(address);
    await shell.expectScreen(screen("Insights"), persona);

    await page.context().clearCookies({ name: sessionCookie });

    const signInStarted = page.waitForRequest(
      (request) => new URL(request.url()).pathname === "/bff/login",
    );
    await page.reload();
    expect(
      new URL((await signInStarted).url()).searchParams.get("returnUrl"),
    ).toBe(address);
    // Keycloak's session is still valid, so it signs the user in again without the form, and the BFF issues a new
    // session cookie.
    await expect(page).toHaveURL(`${environment.baseUrl}${address}`);
    await shell.expectScreen(screen("Insights"), persona);
    const cookies = await page.context().cookies(environment.baseUrl);
    expect(cookies.map((cookie) => cookie.name)).toContain(sessionCookie);
  });
});
