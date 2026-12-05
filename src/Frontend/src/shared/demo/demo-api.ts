import { queryOptions } from "@tanstack/react-query";
import * as z from "zod/mini";
import { ApiError } from "@/shared/api";
import { bffFetch, isLocalUrl } from "@/shared/auth/session";
import { markTourPending } from "@/shared/demo/demo-session";
import type { DemoPersonaKey } from "@/shared/demo/persona-profiles";

/** The BFF's demo endpoints (src/Bff/CareBridge.Bff/README.md, "Demo"). */
export const bffDemoPaths = {
  /** The personas a visitor may sign in as with one click; exists only when the demo sign-in is on (#100). */
  personas: "/bff/demo/personas",
  /** Signs a persona in with one click: `POST { persona, returnUrl }` → `{ redirectUrl }` (#100). */
  signIn: "/bff/demo/sign-in",
  /** The demo data's state: `{ lastResetAt, seed, synthetic }` (#99). */
  status: "/bff/demo/status",
} as const;

const personaKeys: readonly string[] = ["cora", "dr-lee", "omar", "ava"];

function isDemoPersonaKey(key: string): key is DemoPersonaKey {
  return personaKeys.includes(key);
}

const personasSchema = z.object({ personas: z.array(z.string()) });

/**
 * The persona keys the BFF's one-click sign-in offers, or none when it is off. Off, the path does not exist (`401` before
 * a sign-in, `404` after), so any answer but a well-formed `200` means "off", and the landing page offers the normal
 * sign-in only. Keys the SPA does not know are dropped.
 */
export async function fetchDemoPersonas(
  signal?: AbortSignal,
): Promise<readonly DemoPersonaKey[]> {
  const response = await bffFetch(bffDemoPaths.personas, {
    method: "GET",
    signal,
  });
  if (!response.ok) {
    return [];
  }
  const parsed = personasSchema.safeParse(await response.json());
  return parsed.success ? parsed.data.personas.filter(isDemoPersonaKey) : [];
}

/** The demo sign-in's personas, read once per page load (the setting does not change while the BFF runs). */
export function demoPersonasQueryOptions() {
  return queryOptions({
    queryKey: ["bff", "demo", "personas"] as const,
    queryFn: ({ signal }) => fetchDemoPersonas(signal),
    staleTime: "static",
    retry: false,
  });
}

/** The demo data's state, from `GET /bff/demo/status` (#99). */
export interface DemoStatus {
  /** When the demo data was last reset (ISO 8601), or `null` before the first reset. */
  lastResetAt: string | null;
  /** The seed of the synthetic data generator. */
  seed: number | null;
  /** Always true: every record is synthetic. */
  synthetic: boolean;
}

const statusSchema = z.object({
  lastResetAt: z.optional(z.nullable(z.string())),
  seed: z.optional(z.nullable(z.number())),
  synthetic: z.optional(z.boolean()),
});

/**
 * The demo data's state, or `null` when the BFF does not answer with one: the endpoint is #99's, and before it exists
 * (`404`), for a visitor it does not serve (`401`), or with a body that is not a status, the banner shows without a reset
 * time. A failed request is `null` too: the banner is a notice, never an error.
 */
export async function fetchDemoStatus(
  signal?: AbortSignal,
): Promise<DemoStatus | null> {
  const response = await bffFetch(bffDemoPaths.status, {
    method: "GET",
    signal,
  });
  if (!response.ok) {
    return null;
  }
  const parsed = statusSchema.safeParse(await response.json());
  if (!parsed.success) {
    return null;
  }
  const { lastResetAt, seed, synthetic } = parsed.data;
  return {
    lastResetAt:
      lastResetAt !== undefined &&
      lastResetAt !== null &&
      !Number.isNaN(Date.parse(lastResetAt))
        ? lastResetAt
        : null,
    seed: seed ?? null,
    synthetic: synthetic ?? true,
  };
}

/** The demo status for the banner: refreshed every 5 minutes, so a scheduled reset shows up without a reload. */
export function demoStatusQueryOptions() {
  return queryOptions({
    queryKey: ["bff", "demo", "status"] as const,
    queryFn: async ({ signal }) => {
      try {
        return await fetchDemoStatus(signal);
      } catch (error) {
        if (error instanceof Error && error.name === "AbortError") {
          throw error;
        }
        return null;
      }
    },
    staleTime: 60_000,
    refetchInterval: 5 * 60_000,
    retry: false,
  });
}

const signInSchema = z.object({ redirectUrl: z.string() });

/**
 * Signs a demo persona in with one click (#100): the BFF runs the authorization code flow and fills in the identity
 * provider's login form itself, then answers with its own callback URL, which the browser navigates to so the BFF can
 * create the session. Neither a password nor a token comes to the browser. The product tour starts after the sign-in.
 * A URL that is not local is never followed.
 */
export async function signInAsDemoPersona(
  persona: DemoPersonaKey,
  returnUrl = "/",
): Promise<void> {
  const response = await bffFetch(bffDemoPaths.signIn, {
    method: "POST",
    body: JSON.stringify({
      persona,
      returnUrl: isLocalUrl(returnUrl) ? returnUrl : "/",
    }),
  });
  if (!response.ok) {
    throw await ApiError.fromResponse(response);
  }
  const { redirectUrl } = signInSchema.parse(await response.json());
  if (!isLocalUrl(redirectUrl)) {
    throw new Error("The demo sign-in answered with a URL on another site.");
  }
  markTourPending();
  window.location.assign(redirectUrl);
}
