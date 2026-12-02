import { http, HttpResponse } from "msw";
import { describe, expect, it } from "vitest";
import { ApiError, NetworkError } from "@/shared/api";
import { problemResponse } from "@/shared/api/testing/bff";
import { demoPersonas } from "@/shared/auth/demo-personas";
import {
  fetchSession,
  isLocalUrl,
  loginUrl,
  redirectToLogin,
  sessionQueryKey,
  sessionQueryOptions,
  signOut,
} from "@/shared/auth/session";
import {
  logoutHandler,
  sessionHandler,
} from "@/shared/auth/testing/bff-session";
import { stubLocationAssign } from "@/shared/testing/browser-apis";
import { createTestQueryClient, server } from "@/test";

describe("fetchSession", () => {
  it("returns the signed-in user, asking with X-CSRF (the handler rejects a request without it)", async () => {
    server.use(sessionHandler(demoPersonas.drLee));

    await expect(fetchSession()).resolves.toEqual(demoPersonas.drLee);
  });

  it("returns null for an anonymous visitor (401)", async () => {
    await expect(fetchSession()).resolves.toBeNull();
  });

  it("throws the problem of any other failure, so a broken BFF is not taken for signed out", async () => {
    server.use(
      http.get("/bff/user", () =>
        problemResponse(500, { title: "Internal Server Error" }),
      ),
    );

    await expect(fetchSession()).rejects.toMatchObject({
      name: "ApiError",
      status: 500,
    });
  });

  it("throws NetworkError when the BFF cannot be reached", async () => {
    server.use(http.get("/bff/user", () => HttpResponse.error()));

    await expect(fetchSession()).rejects.toBeInstanceOf(NetworkError);
  });

  it("keeps the AbortError of a cancelled request", async () => {
    const controller = new AbortController();
    controller.abort();

    await expect(fetchSession(controller.signal)).rejects.toMatchObject({
      name: "AbortError",
    });
  });

  it("rejects a body that is not a user", async () => {
    const notAUser: unknown = { sub: 42 };
    server.use(http.get("/bff/user", () => Response.json(notAUser)));

    await expect(fetchSession()).rejects.toThrow();
  });
});

describe("sessionQueryOptions", () => {
  it("caches the session for the page's lifetime", async () => {
    server.use(sessionHandler(demoPersonas.cora));
    const queryClient = createTestQueryClient();

    await queryClient.query(sessionQueryOptions());
    await queryClient.invalidateQueries();

    expect(queryClient.getQueryData(sessionQueryKey)).toEqual(
      demoPersonas.cora,
    );
    expect(queryClient.getQueryState(sessionQueryKey)?.dataUpdateCount).toBe(1);
  });
});

describe("loginUrl", () => {
  it("returns to the path and query it is given, encoded", () => {
    expect(loginUrl("/cases?status=active&page=2")).toBe(
      "/bff/login?returnUrl=%2Fcases%3Fstatus%3Dactive%26page%3D2",
    );
  });

  it.each([
    "https://evil.example/",
    "//evil.example/",
    "/\\evil.example",
    "cases",
  ])("returns to / instead of %s", (returnUrl) => {
    expect(loginUrl(returnUrl)).toBe("/bff/login?returnUrl=%2F");
  });
});

describe("isLocalUrl", () => {
  it("accepts a path on this origin only", () => {
    expect(isLocalUrl("/bff/logout/end-session?handle=abc")).toBe(true);
    expect(isLocalUrl("/")).toBe(true);
    expect(isLocalUrl("//evil.example")).toBe(false);
    expect(isLocalUrl("https://evil.example")).toBe(false);
  });
});

describe("redirectToLogin", () => {
  it("navigates the browser to the BFF's sign-in", () => {
    const assign = stubLocationAssign();

    redirectToLogin("/alerts");

    expect(assign).toHaveBeenCalledExactlyOnceWith(
      "/bff/login?returnUrl=%2Falerts",
    );
  });
});

describe("signOut", () => {
  it("posts to /bff/logout with X-CSRF, then follows the logout URL", async () => {
    const assign = stubLocationAssign();
    server.use(logoutHandler("/bff/logout/end-session?handle=h-1"));

    await signOut();

    expect(assign).toHaveBeenCalledExactlyOnceWith(
      "/bff/logout/end-session?handle=h-1",
    );
  });

  it("goes home instead of following a logout URL to another site", async () => {
    const assign = stubLocationAssign();
    server.use(logoutHandler("https://evil.example/"));

    await signOut();

    expect(assign).toHaveBeenCalledExactlyOnceWith("/");
  });

  it("throws, and stays on the page, when the BFF fails", async () => {
    const assign = stubLocationAssign();
    server.use(
      http.post("/bff/logout", () =>
        problemResponse(502, { title: "Bad Gateway" }),
      ),
    );

    await expect(signOut()).rejects.toBeInstanceOf(ApiError);
    expect(assign).not.toHaveBeenCalled();
  });
});
