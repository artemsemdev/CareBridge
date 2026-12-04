import { HttpTransportType, HubConnectionBuilder } from "@microsoft/signalr";
import { describe, expect, it, vi } from "vitest";
import {
  createLiveConnection,
  liveRetryDelays,
  liveRetryPolicy,
  nextLiveRetryDelay,
} from "@/shared/live/hub-connection";

describe("the reconnect back-off", () => {
  it("follows the delays without jitter at the midpoint, and stays at the last one", () => {
    const midpoint = () => 0.5;

    expect(
      [0, 1, 2, 3, 4, 5, 50].map((count) =>
        nextLiveRetryDelay(count, midpoint),
      ),
    ).toEqual([0, 2_000, 5_000, 10_000, 30_000, 30_000, 30_000]);
  });

  it("spreads each delay by at most 20 % either way, and keeps the first retry immediate", () => {
    expect(nextLiveRetryDelay(0, () => 0)).toBe(0);
    expect(nextLiveRetryDelay(1, () => 0)).toBe(1_600);
    expect(nextLiveRetryDelay(1, () => 1)).toBe(2_400);
    expect(nextLiveRetryDelay(4, () => 0)).toBe(24_000);
    expect(nextLiveRetryDelay(4, () => 1)).toBe(36_000);
  });

  it("never gives up", () => {
    for (const previousRetryCount of [0, 4, 1_000]) {
      const delay = liveRetryPolicy.nextRetryDelayInMilliseconds({
        previousRetryCount,
        elapsedMilliseconds: previousRetryCount * 30_000,
        retryReason: new Error("down"),
      });
      expect(delay).not.toBeNull();
      expect(delay).toBeLessThanOrEqual(liveRetryDelays[4] * 1.2);
    }
  });
});

describe("the hub connection", () => {
  it("connects to the BFF's hub on this origin with the anti-forgery header, WebSockets or long polling", () => {
    const withUrl = vi.spyOn(HubConnectionBuilder.prototype, "withUrl");

    const connection = createLiveConnection();

    expect(connection.baseUrl).toBe(
      new URL("/bff/hubs/live", globalThis.location.origin).toString(),
    );
    expect(withUrl).toHaveBeenCalledWith(expect.any(String), {
      transport: HttpTransportType.WebSockets | HttpTransportType.LongPolling,
      headers: { "X-CSRF": "1" },
      withCredentials: true,
    });
    expect(connection.state).toBe("Disconnected");
  });
});
