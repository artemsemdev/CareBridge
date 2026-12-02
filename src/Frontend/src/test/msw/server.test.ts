import { http, HttpResponse } from "msw";
import { describe, expect, it, vi } from "vitest";
import { server } from "@/test";

// Self-tests of the MSW set-up in src/test/setup.ts: a handler answers the SPA's relative API calls, and a request
// no handler answers fails instead of reaching the network.
describe("the MSW server", () => {
  it("answers a relative API request with the handler a test adds", async () => {
    server.use(
      http.get("/api/ping", () => HttpResponse.json({ status: "ok" })),
    );

    const response = await fetch("/api/ping");

    expect(response.status).toBe(200);
    expect(await response.json()).toEqual({ status: "ok" });
  });

  it("fails a request that no handler answers", async () => {
    // MSW reports the unhandled request with console.error; keep the expected report out of the test output.
    const consoleError = vi
      .spyOn(console, "error")
      .mockImplementation(() => undefined);

    await expect(fetch("/api/not-mocked")).rejects.toThrow(TypeError);

    expect(consoleError).toHaveBeenCalledWith(
      expect.stringContaining("GET /api/not-mocked"),
    );
  });
});
