import { expect, test } from "../../support/fixtures.ts";

// The seed fixture's contract (support/seed.ts): an API client on the BFF's origin with the persona's session and the
// X-CSRF header. There is nothing to seed before M3, so this checks the client against the BFF's own endpoint.
test.describe("the seed fixture", () => {
  test.use({ persona: "ava" });

  test("calls the BFF as the persona, with the CSRF header", async ({
    seed,
    signedInAs,
  }) => {
    const response = await seed.api.get("/bff/user");

    expect(response.status()).toBe(200);
    const user = (await response.json()) as { name: string; roles: string[] };
    expect(user.name).toBe(signedInAs.displayName);
    expect(user.roles).toEqual(["Auditor"]);
  });

  test("is refused by the BFF without a valid CSRF header", async ({
    seed,
  }) => {
    const response = await seed.api.get("/bff/user", {
      headers: { "X-CSRF": "0" },
    });

    expect(response.status()).toBe(401);
  });
});
