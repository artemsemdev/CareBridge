import { http, HttpResponse } from "msw";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/shared/api";
import {
  demoStatusQueryOptions,
  fetchDemoPersonas,
  fetchDemoStatus,
  signInAsDemoPersona,
} from "@/shared/demo/demo-api";
import {
  clearPendingPersona,
  clearTourPending,
  isTourPending,
  markTourPending,
  pendingPersona,
  setPendingPersona,
} from "@/shared/demo/demo-session";
import {
  demoPersonasHandler,
  demoSignInHandler,
  demoStatusHandler,
} from "@/shared/demo/testing/demo-handlers";
import { stubLocationAssign } from "@/shared/testing/browser-apis";
import { createTestQueryClient, server } from "@/test";

afterEach(() => {
  sessionStorage.clear();
});

describe("fetchDemoPersonas", () => {
  it("returns the keys the BFF offers, asking with X-CSRF (the handler rejects a request without it)", async () => {
    server.use(demoPersonasHandler(["cora", "dr-lee"]));

    await expect(fetchDemoPersonas()).resolves.toEqual(["cora", "dr-lee"]);
  });

  it("drops keys the SPA does not know", async () => {
    server.use(
      http.get("/bff/demo/personas", () =>
        HttpResponse.json({ personas: ["cora", "mallory"] }),
      ),
    );

    await expect(fetchDemoPersonas()).resolves.toEqual(["cora"]);
  });

  it.each([401, 404, 500])(
    "takes %i for the demo sign-in being off",
    async (status) => {
      server.use(
        http.get("/bff/demo/personas", () =>
          HttpResponse.json({ title: "No" }, { status }),
        ),
      );

      await expect(fetchDemoPersonas()).resolves.toEqual([]);
    },
  );

  it("takes a body that is not a persona list for off", async () => {
    server.use(
      http.get("/bff/demo/personas", () => HttpResponse.json(["cora"])),
    );

    await expect(fetchDemoPersonas()).resolves.toEqual([]);
  });
});

describe("fetchDemoStatus", () => {
  it("returns the last reset of #99's endpoint", async () => {
    server.use(
      demoStatusHandler({
        lastResetAt: "2026-12-05T06:00:00Z",
        seed: 42,
        synthetic: true,
      }),
    );

    await expect(fetchDemoStatus()).resolves.toEqual({
      lastResetAt: "2026-12-05T06:00:00Z",
      seed: 42,
      synthetic: true,
    });
  });

  it("keeps a null last reset (no reset yet)", async () => {
    server.use(
      demoStatusHandler({ lastResetAt: null, seed: 7, synthetic: true }),
    );

    await expect(fetchDemoStatus()).resolves.toMatchObject({
      lastResetAt: null,
    });
  });

  it("is null while the endpoint does not exist (404), as before #99", async () => {
    await expect(fetchDemoStatus()).resolves.toBeNull();
  });

  it("turns an unreadable time into no time, and a body that is not a status into null", async () => {
    server.use(
      http.get("/bff/demo/status", () =>
        HttpResponse.json({ lastResetAt: "yesterday" }),
      ),
    );
    await expect(fetchDemoStatus()).resolves.toEqual({
      lastResetAt: null,
      seed: null,
      synthetic: true,
    });

    server.use(
      http.get("/bff/demo/status", () => HttpResponse.json({ lastResetAt: 5 })),
    );
    await expect(fetchDemoStatus()).resolves.toBeNull();
  });

  it("is null in the query when the BFF cannot be reached: the banner is a notice, never an error", async () => {
    server.use(http.get("/bff/demo/status", () => HttpResponse.error()));
    const queryClient = createTestQueryClient();

    await expect(
      queryClient.query(demoStatusQueryOptions()),
    ).resolves.toBeNull();
  });
});

describe("signInAsDemoPersona", () => {
  it("posts the persona with X-CSRF, marks the tour and navigates to the BFF's callback", async () => {
    const assign = stubLocationAssign();
    const received: unknown[] = [];
    server.use(
      demoSignInHandler(
        { redirectUrl: "/signin-oidc?code=c-1&state=s-1" },
        received,
      ),
    );

    await signInAsDemoPersona("dr-lee", "/alerts");

    expect(received).toEqual([{ persona: "dr-lee", returnUrl: "/alerts" }]);
    expect(assign).toHaveBeenCalledExactlyOnceWith(
      "/signin-oidc?code=c-1&state=s-1",
    );
    expect(isTourPending()).toBe(true);
  });

  it("sends a non-local return URL as /", async () => {
    stubLocationAssign();
    const received: unknown[] = [];
    server.use(demoSignInHandler({ redirectUrl: "/signin-oidc" }, received));

    await signInAsDemoPersona("cora", "https://evil.example/");

    expect(received).toEqual([{ persona: "cora", returnUrl: "/" }]);
  });

  it("never follows a URL to another site", async () => {
    const assign = stubLocationAssign();
    server.use(demoSignInHandler({ redirectUrl: "https://evil.example/" }));

    await expect(signInAsDemoPersona("cora")).rejects.toThrow("another site");
    expect(assign).not.toHaveBeenCalled();
    expect(isTourPending()).toBe(false);
  });

  it("throws the BFF's problem and stays on the page", async () => {
    const assign = stubLocationAssign();
    server.use(demoSignInHandler({ status: 502 }));

    await expect(signInAsDemoPersona("omar")).rejects.toBeInstanceOf(ApiError);
    expect(assign).not.toHaveBeenCalled();
  });
});

describe("the demo's session flags", () => {
  it("remembers the pending tour and persona in this tab until cleared", () => {
    markTourPending();
    setPendingPersona("ava");

    expect(isTourPending()).toBe(true);
    expect(pendingPersona()).toBe("ava");

    clearTourPending();
    clearPendingPersona();

    expect(isTourPending()).toBe(false);
    expect(pendingPersona()).toBeNull();
  });

  it("does without storage when the browser blocks it", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
      throw new Error("blocked");
    });
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new Error("blocked");
    });

    expect(() => {
      markTourPending();
    }).not.toThrow();
    expect(isTourPending()).toBe(false);
    expect(pendingPersona()).toBeNull();
  });
});
