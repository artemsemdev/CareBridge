import { queryOptions } from "@tanstack/react-query";
import * as z from "zod/mini";
import { ApiError, NetworkError, csrfHeader } from "@/shared/api";
import { parseCurrentUser } from "@/shared/auth/current-user";
import type { CurrentUser } from "@/shared/auth/types";

/**
 * The session as the SPA sees it: the signed-in user from `GET /bff/user`, or `null` for an anonymous visitor. The
 * session itself is the BFF's cookie (ADR-018 §1); the SPA never sees a token.
 */
export type Session = CurrentUser | null;

/** The BFF's own endpoints (src/Bff/CareBridge.Bff/README.md). */
export const bffPaths = {
  user: "/bff/user",
  login: "/bff/login",
  logout: "/bff/logout",
} as const;

/**
 * A same-origin request to the BFF with `X-CSRF: 1`, which every `/bff/*` call except the two browser navigations
 * needs. A failed `fetch` becomes a `NetworkError`, as in the API client; a cancelled one keeps its `AbortError`.
 * A JSON `body` gets its `Content-Type`.
 */
export async function bffFetch(
  path: string,
  init: Omit<RequestInit, "headers">,
): Promise<Response> {
  try {
    // Absolute, like the API client: Node's fetch, which the tests run on, does not resolve relative URLs.
    return await globalThis.fetch(new URL(path, globalThis.location.origin), {
      ...init,
      credentials: "same-origin",
      headers: {
        [csrfHeader.name]: csrfHeader.value,
        Accept: "application/json",
        ...(typeof init.body === "string"
          ? { "Content-Type": "application/json" }
          : {}),
      },
    });
  } catch (error) {
    if (error instanceof Error && error.name === "AbortError") {
      throw error;
    }
    throw new NetworkError(error);
  }
}

/**
 * Reads the session: the user on `200`, `null` on `401` (nobody is signed in, or the session has expired). Any other
 * failure throws `ApiError` or `NetworkError`, and a body that is not a user throws, so a broken BFF is never mistaken
 * for "signed out".
 */
export async function fetchSession(signal?: AbortSignal): Promise<Session> {
  const response = await bffFetch(bffPaths.user, { method: "GET", signal });
  if (response.status === 401) {
    return null;
  }
  if (!response.ok) {
    throw await ApiError.fromResponse(response);
  }
  return parseCurrentUser(await response.json());
}

export const sessionQueryKey = ["bff", "user"] as const;

/**
 * The session query, read once per page load by the root route's `beforeLoad` (src/routes/__root.tsx). It is
 * `static`, never refetched, not even by `invalidateQueries`: the session only starts and ends with a full page load
 * (the sign-in and the sign-out are browser navigations through the BFF), and a session that expires in between
 * shows up as a `401` from the API, which the query client's `onUnauthorized` turns into a new sign-in.
 */
export function sessionQueryOptions() {
  return queryOptions({
    queryKey: sessionQueryKey,
    queryFn: ({ signal }) => fetchSession(signal),
    staleTime: "static",
  });
}

/**
 * True for a URL on this origin that a redirect may go to: a path that starts with one `/`, as the BFF's own check
 * (`BffPaths.IsLocalUrl`). `//host` and `/\host` are other origins to a browser.
 */
export function isLocalUrl(url: string): boolean {
  return url.startsWith("/") && !url.startsWith("//") && !url.startsWith("/\\");
}

/** The BFF's sign-in URL, which comes back to `returnUrl` (a local URL: path and query) afterwards. */
export function loginUrl(returnUrl: string): string {
  const target = isLocalUrl(returnUrl) ? returnUrl : "/";
  return `${bffPaths.login}?${new URLSearchParams({ returnUrl: target }).toString()}`;
}

/**
 * Starts the sign-in: a full browser navigation to `/bff/login`, never `fetch` (the identity provider's login page
 * must load as a page) and never a router navigation (the route is the BFF's, not the SPA's).
 */
export function redirectToLogin(returnUrl: string): void {
  window.location.assign(loginUrl(returnUrl));
}

const logoutResultSchema = z.object({ logoutUrl: z.string() });

/**
 * Signs out: `POST /bff/logout` (with `X-CSRF: 1`) ends the BFF session, then the browser navigates to the
 * `logoutUrl` it returns, which ends the session at the identity provider too and comes back to `/`. A URL that is
 * not local is replaced with `/`, so a tampered response cannot send the user to another site.
 */
export async function signOut(): Promise<void> {
  const response = await bffFetch(bffPaths.logout, { method: "POST" });
  if (!response.ok) {
    throw await ApiError.fromResponse(response);
  }
  const { logoutUrl } = logoutResultSchema.parse(await response.json());
  window.location.assign(isLocalUrl(logoutUrl) ? logoutUrl : "/");
}
