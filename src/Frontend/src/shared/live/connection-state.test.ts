import { act, renderHook } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import {
  getLiveConnectionState,
  liveRefetchInterval,
  liveSafetyNetInterval,
  setLiveConnectionState,
  subscribeLiveConnectionState,
  useLiveConnectionState,
} from "@/shared/live/connection-state";

describe("the live connection state", () => {
  it("starts disconnected and tells subscribers about each change, once", () => {
    expect(getLiveConnectionState()).toBe("disconnected");
    const listener = vi.fn();
    const unsubscribe = subscribeLiveConnectionState(listener);

    setLiveConnectionState("connected");
    setLiveConnectionState("connected");
    setLiveConnectionState("reconnecting");
    unsubscribe();
    setLiveConnectionState("disconnected");

    expect(listener).toHaveBeenCalledTimes(2);
    expect(getLiveConnectionState()).toBe("disconnected");
  });

  it("re-renders a component that reads it", () => {
    const { result } = renderHook(() => useLiveConnectionState());
    expect(result.current).toBe("disconnected");

    act(() => {
      setLiveConnectionState("connected");
    });

    expect(result.current).toBe("connected");
  });
});

describe("the polling fallback", () => {
  it("polls at the base interval without a live connection, and as a safety net with one", () => {
    const interval = liveRefetchInterval(30_000);

    expect(interval()).toBe(30_000);
    setLiveConnectionState("connected");
    expect(interval()).toBe(liveSafetyNetInterval);
    setLiveConnectionState("reconnecting");
    expect(interval()).toBe(30_000);
  });

  it("never polls more often because of the connection", () => {
    setLiveConnectionState("connected");

    expect(liveRefetchInterval(10 * 60_000)()).toBe(10 * 60_000);
  });
});
