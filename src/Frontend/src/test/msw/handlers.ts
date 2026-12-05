import type { AnyHandler } from "msw";
import { auditHandlers } from "@/features/audit/testing/audit-handlers";
import { careManagementHandlers } from "@/features/care-management/testing/handlers";
import { coordinationHandlers } from "@/features/coordination/testing/handlers";
import { insightsHandlers } from "@/features/insights/testing/insights-handlers";
import { timelineHandlers } from "@/features/insights/testing/timeline-handlers";
import { monitoringHandlers } from "@/features/monitoring/testing/handlers";
import { notificationHandlers } from "@/features/notifications/testing/notification-handlers";
import { generatedHandlers } from "@/shared/api/generated/testing";
import { bffSessionHandlers } from "@/shared/auth/testing/bff-session";
import { demoHandlers } from "@/shared/demo/testing/demo-handlers";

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
 * - The BFF's own endpoints (#54): `GET /bff/user` answers `401`, so every test starts signed out, and
 *   `POST /bff/logout` answers a logout URL. A test signs a persona in with `server.use(sessionHandler(demoPersonas.cora))`
 *   or `renderRoute(path, { user })` (src/test/router.tsx).
 * - The BFF's demo endpoints (#100): the one-click demo sign-in is off (`GET /bff/demo/personas` answers `401`) and
 *   `GET /bff/demo/status` answers `404`, as before #99. `demoPersonasHandler` and `demoStatusHandler` change them.
 * - A single test changes the API for itself with `server.use(...)`; the setup resets those after every test.
 *
 * Any request no handler answers fails the test (`onUnhandledFrame: "error"` in src/test/setup.ts).
 */
export const handlers: AnyHandler[] = [
  ...bffSessionHandlers,
  ...demoHandlers,
  ...careManagementHandlers,
  ...monitoringHandlers,
  ...coordinationHandlers,
  ...notificationHandlers,
  ...insightsHandlers,
  ...timelineHandlers,
  ...auditHandlers,
  ...generatedHandlers,
];
