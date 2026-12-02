import type { APIRequestContext } from "@playwright/test";

/**
 * Test data seeding (test strategy §5.5: each test owns its data). The contract:
 *
 * - **Through the BFF, as the persona.** Data is created with the same API calls the SPA makes: `/api/<context>/...` on
 *   the BFF's origin, with the persona's session cookie and the `X-CSRF: 1` header. No direct database access and no
 *   service tokens, so seeding works against Aspire and against a deployed environment (#59) alike, and the
 *   authorization matrix applies to it.
 * - **Synthetic only** (ADR-010, test strategy §8): builders with generated identifiers, never real-looking PHI.
 * - **Owned by the test.** Each test seeds what it reads, with unique identifiers, so tests run in parallel and in any
 *   order. A seeder that creates something registers how to remove it with `onCleanup`, where the API allows that.
 *
 * There is no v2 data to seed yet: the first context API arrives in M3 (care management). M3 adds methods here, for
 * example `caseFor(builder)`, that POST through `api` and return what the API returned. Until then the fixture provides
 * only the client and the clean-up hook.
 */
export interface Seed {
  /**
   * An API client on the BFF's origin with the persona's session and `X-CSRF: 1`: `seed.api.post("/api/<context>/...")`.
   * Disposed after the test.
   */
  readonly api: APIRequestContext;
  /** Registers a clean-up that runs after the test, the last registered first. */
  onCleanup(cleanup: () => Promise<void>): void;
}

/** Creates the seed for one test; `dispose` runs the clean-ups and disposes the API client. */
export function createSeed(api: APIRequestContext): {
  seed: Seed;
  dispose: () => Promise<void>;
} {
  const cleanups: (() => Promise<void>)[] = [];
  return {
    seed: {
      api,
      onCleanup(cleanup) {
        cleanups.push(cleanup);
      },
    },
    async dispose() {
      const errors: unknown[] = [];
      for (const cleanup of cleanups.reverse()) {
        try {
          await cleanup();
        } catch (error) {
          errors.push(error);
        }
      }
      await api.dispose();
      if (errors.length > 0) {
        throw new AggregateError(errors, "A seed clean-up failed.");
      }
    },
  };
}
