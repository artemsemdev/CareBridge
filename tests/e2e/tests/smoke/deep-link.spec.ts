import { environment } from "../../support/environment.ts";
import { expect, test } from "../../support/fixtures.ts";
import { personas, screen } from "../../support/personas.ts";

// A bookmarked address with filters, opened without a session: the BFF serves index.html for the client-side route,
// the route's guard sends the browser to /bff/login with the address as returnUrl, and after the sign-in the
// BFF returns to that address, its filters included (src/Frontend/README.md, "Routing and session").
test(
  "an anonymous deep link signs in and returns to the same address with its filters",
  { tag: "@smoke" },
  async ({ page, shell, login }) => {
    const persona = personas.cora;
    const deepLink = "/cases?status=active&patientRef=PT-9000";

    const signInStarted = page.waitForRequest(
      (request) => new URL(request.url()).pathname === "/bff/login",
    );
    await page.goto(deepLink);

    const loginUrl = new URL((await signInStarted).url());
    expect(loginUrl.searchParams.get("returnUrl")).toBe(deepLink);
    await login.signIn(persona);

    await expect(page).toHaveURL(`${environment.baseUrl}${deepLink}`);
    await shell.expectScreen(screen("Cases"), persona);
    await expect(
      shell.main
        .getByRole("group", { name: "Filter by status" })
        .getByRole("button", { name: "Active" }),
    ).toHaveAttribute("aria-pressed", "true");
    await expect(
      shell.main.getByRole("searchbox", { name: "Patient reference" }),
    ).toHaveValue("PT-9000");
  },
);
