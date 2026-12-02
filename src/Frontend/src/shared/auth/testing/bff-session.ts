import { http, HttpResponse } from "msw";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";
import { bffPaths } from "@/shared/auth/session";
import type { CurrentUser } from "@/shared/auth/types";

/**
 * `GET /bff/user` as the BFF answers it: the user (one of `demoPersonas`) or, for `null`, the `401` of an anonymous
 * visitor. Like the BFF, it rejects a request without `X-CSRF: 1`. Use it with `server.use(...)`, or through
 * `renderRoute(path, { user })` (src/test/router.tsx).
 */
export function sessionHandler(user: CurrentUser | null) {
  return http.get(bffPaths.user, ({ request }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    return user === null
      ? problemResponse(401, { title: "Unauthorized" })
      : HttpResponse.json(user, { headers: { "Cache-Control": "no-store" } });
  });
}

/**
 * `POST /bff/logout` as the BFF answers it: `{ logoutUrl }`, the end-session navigation with a single-use handle.
 * Like the BFF, it rejects a request without `X-CSRF: 1`.
 */
export function logoutHandler(
  logoutUrl = "/bff/logout/end-session?handle=synthetic-handle",
) {
  return http.post(bffPaths.logout, ({ request }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    return HttpResponse.json({ logoutUrl });
  });
}

/** The BFF's own endpoints for every test (src/test/msw/handlers.ts): nobody is signed in. */
export const bffSessionHandlers = [sessionHandler(null), logoutHandler()];
