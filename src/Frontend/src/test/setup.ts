// Runs before every test file (setupFiles in vitest.config.ts).
import "@testing-library/jest-dom/vitest";
import { cleanup, configure } from "@testing-library/react";
import { afterAll, afterEach, beforeAll, beforeEach, expect } from "vitest";
import { setLiveConnectionState } from "@/shared/live/connection-state";
import { liveConnectionFactory } from "@/shared/live/hub-connection";
import {
  createFakeLiveConnection,
  createdLiveConnections,
} from "@/shared/live/testing/fake-live-connection";
import { toHaveNoViolations } from "@/test/axe";
import { server } from "@/test/msw/server";

expect.extend({ toHaveNoViolations });

// findBy* and waitFor give up after 1 s by default. The first test in a file loads its route's code on demand, which on
// a busy CI runner can take longer, so the first query timed out while later ones passed. 3 s stays inside the 5 s test
// timeout, so a real failure still reports the query that did not match.
configure({ asyncUtilTimeout: 3000 });

// A request that no handler answers is an error, not a silent pass-through to the network.
beforeAll(() => {
  server.listen({ onUnhandledFrame: "error" });
});

// The live updates hook (#81) mounts with every signed-in shell. No test opens a real hub connection: the factory
// hands out fakes, which a test reaches through `createdLiveConnections` to push events.
const createLiveConnection = liveConnectionFactory.create;
beforeEach(() => {
  createdLiveConnections.length = 0;
  liveConnectionFactory.create = createFakeLiveConnection;
});

afterEach(() => {
  // The tests import describe/it/expect explicitly (no Vitest globals), so Testing Library cannot register its own
  // automatic cleanup: unmount what the test rendered here.
  cleanup();
  server.resetHandlers();
  liveConnectionFactory.create = createLiveConnection;
  setLiveConnectionState("disconnected");
});

afterAll(() => {
  server.close();
});
