// Runs before every test file (setupFiles in vitest.config.ts).
import "@testing-library/jest-dom/vitest";
import { cleanup } from "@testing-library/react";
import { afterAll, afterEach, beforeAll, expect } from "vitest";
import { toHaveNoViolations } from "@/test/axe";
import { server } from "@/test/msw/server";

expect.extend({ toHaveNoViolations });

// A request that no handler answers is an error, not a silent pass-through to the network.
beforeAll(() => {
  server.listen({ onUnhandledFrame: "error" });
});

afterEach(() => {
  // The tests import describe/it/expect explicitly (no Vitest globals), so Testing Library cannot register its own
  // automatic cleanup: unmount what the test rendered here.
  cleanup();
  server.resetHandlers();
});

afterAll(() => {
  server.close();
});
