import type { AnyHandler } from "msw";

/**
 * The default MSW request handlers: the API every test starts with. Mock the BFF API with relative paths
 * (`http.get("/api/...")`), the way the SPA calls it from its own origin.
 *
 * - A feature keeps its handlers, and the synthetic data factories they use, in its test-only `testing/` folder
 *   (`src/features/<context>/testing/handlers.ts`) and adds them to this list.
 * - The handlers generated from the OpenAPI documents (#53) are added here the same way.
 * - A single test changes the API for itself with `server.use(...)`; the setup resets those after every test.
 *
 * Any request no handler answers fails the test (`onUnhandledFrame: "error"` in src/test/setup.ts).
 */
export const handlers: AnyHandler[] = [];
