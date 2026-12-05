import { http, HttpResponse } from "msw";
import {
  problemResponse,
  rejectWithoutCsrfHeader,
} from "@/shared/api/testing/bff";
import { bffDemoPaths } from "@/shared/demo/demo-api";
import type { DemoStatus } from "@/shared/demo/demo-api";
import type { DemoPersonaKey } from "@/shared/demo/persona-profiles";

/**
 * `GET /bff/demo/personas` as the BFF answers it (#100): the persona keys with the demo sign-in on, or, for `null`, the
 * `401` of a path that does not exist while it is off (the `/bff` catch-all before a sign-in).
 */
export function demoPersonasHandler(
  personas: readonly DemoPersonaKey[] | null,
) {
  return http.get(bffDemoPaths.personas, ({ request }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    return personas === null
      ? problemResponse(401, { title: "Unauthorized" })
      : HttpResponse.json({ personas });
  });
}

/** The demo's four personas, as the AppHost configures them. */
export const allDemoPersonaKeys: readonly DemoPersonaKey[] = [
  "cora",
  "dr-lee",
  "omar",
  "ava",
];

/**
 * `GET /bff/demo/status` (#99's endpoint): the status, or, for `null`, the `404` of a BFF that does not have it yet.
 */
export function demoStatusHandler(status: DemoStatus | null) {
  return http.get(bffDemoPaths.status, ({ request }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    return status === null
      ? problemResponse(404, { title: "Not Found" })
      : HttpResponse.json(status);
  });
}

/**
 * `POST /bff/demo/sign-in` as the BFF answers it: the callback URL to navigate to, or the given problem status. Records
 * each request's body in `received`.
 */
export function demoSignInHandler(
  result: { redirectUrl: string } | { status: number },
  received: unknown[] = [],
) {
  return http.post(bffDemoPaths.signIn, async ({ request }) => {
    const rejected = rejectWithoutCsrfHeader(request);
    if (rejected !== undefined) {
      return rejected;
    }
    received.push(await request.json());
    return "status" in result
      ? problemResponse(result.status, {
          title: "Demo sign-in failed",
          detail: "The identity provider did not sign the persona in.",
        })
      : HttpResponse.json(result);
  });
}

/** The BFF's demo endpoints for every test (src/test/msw/handlers.ts): the demo sign-in off, no demo status yet. */
export const demoHandlers = [
  demoPersonasHandler(null),
  demoStatusHandler(null),
];
