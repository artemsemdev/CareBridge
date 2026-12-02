import { environment } from "../../support/environment.ts";
import { expect, test } from "../../support/fixtures.ts";
import { passwordOf, personas, screen } from "../../support/personas.ts";

// A bookmarked address with filters, opened without a session: the BFF serves index.html for the client-side route,
// the route's guard sends the browser to /bff/login with the address as returnUrl, and after the Keycloak sign-in the
// BFF returns to that address, filters and page included (src/Frontend/README.md, "Routing and session").
test(
  "an anonymous deep link signs in and returns to the same address with its filters",
  { tag: "@smoke" },
  async ({ page, shell, keycloak }) => {
    const persona = personas.cora;
    const deepLink = "/cases?status=active&page=2";

    const signInStarted = page.waitForRequest(
      (request) => new URL(request.url()).pathname === "/bff/login",
    );
    await page.goto(deepLink);

    const loginUrl = new URL((await signInStarted).url());
    expect(loginUrl.searchParams.get("returnUrl")).toBe(deepLink);
    await keycloak.signIn(persona.userName, passwordOf(persona));

    await expect(page).toHaveURL(`${environment.baseUrl}${deepLink}`);
    await shell.expectScreen(screen("Cases"), persona);
    await expect(
      shell.main
        .getByRole("group", { name: "Filter by status" })
        .getByRole("button", { name: "Active" }),
    ).toHaveAttribute("aria-pressed", "true");
    await expect(shell.main).toContainText("Showing active cases, page 2.");
  },
);
