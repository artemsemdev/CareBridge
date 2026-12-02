import type { AnyHandler } from "msw";
import { generatedHandlers } from "@/shared/api/generated/testing";

/**
 * The default MSW request handlers: the API every test starts with. Mock the BFF API with relative paths
 * (`http.get("/api/...")`), the way the SPA calls it from its own origin.
 *
 * - A feature keeps its handlers, and the synthetic data factories they use, in its test-only `testing/` folder
 *   (`src/features/<context>/testing/handlers.ts`) and adds them to this list, before the generated ones: MSW
 *   answers with the first handler that matches.
 * - Last come the handlers generated from the OpenAPI documents (`pnpm api:generate`, #53): one per operation of
 *   every context in openapi.config.ts, answering with its OpenAPI example and rejecting a request without
 *   `X-CSRF: 1` with a `401`, like the BFF.
 * - A single test changes the API for itself with `server.use(...)`; the setup resets those after every test.
 *
 * Any request no handler answers fails the test (`onUnhandledFrame: "error"` in src/test/setup.ts).
 */
export const handlers: AnyHandler[] = [...generatedHandlers];
