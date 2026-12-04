import { act, screen, waitFor } from "@testing-library/react";
import { toast } from "sonner";
import { describe, expect, it, vi } from "vitest";
import {
  alertId,
  sampleAlerts,
} from "@/features/monitoring/testing/alert-fixtures";
import { AlertApiFake } from "@/features/monitoring/testing/alert-handlers";
import { fixtureNow } from "@/features/monitoring/testing/observation-fixtures";
import { demoPersonas } from "@/shared/auth/demo-personas";
import { getLiveConnectionState } from "@/shared/live";
import { createdLiveConnections } from "@/shared/live/testing/fake-live-connection";
import { server } from "@/test";
import { renderRoute } from "@/test/router";

// The live updates hook as the root layout mounts it (#81): one connection while a user is signed in, none otherwise,
// and pushes that refresh what the shell shows.

function alertsLink() {
  return screen.getByRole("link", { name: /^Alerts/ });
}

function onlyConnection() {
  expect(createdLiveConnections).toHaveLength(1);
  const [connection] = createdLiveConnections;
  if (connection === undefined) {
    throw new Error("No live connection.");
  }
  return connection;
}

describe("the live connection of the shell", () => {
  it("is not opened for an anonymous visitor", async () => {
    renderRoute("/");

    expect(
      await screen.findByRole("heading", { name: "You are not signed in" }),
    ).toBeVisible();
    expect(createdLiveConnections).toHaveLength(0);
  });

  it("is opened once for a signed-in user, and closed with the shell", async () => {
    const { unmount } = renderRoute("/", { user: demoPersonas.ava });
    await screen.findByRole("navigation", { name: "Main" });

    const connection = onlyConnection();
    expect(connection.startCalls).toBe(1);
    act(() => {
      connection.connect();
    });
    await waitFor(() => {
      expect(getLiveConnectionState()).toBe("connected");
    });

    unmount();

    expect(connection.stopCalls).toBe(1);
    expect(getLiveConnectionState()).toBe("disconnected");
    expect(createdLiveConnections).toHaveLength(1);
  });

  it("refreshes the alert counter on a push, and polls only as a safety net while connected", async () => {
    vi.useFakeTimers({ toFake: ["Date", "setInterval", "clearInterval"] });
    vi.setSystemTime(new Date(fixtureNow));
    const fake = new AlertApiFake(sampleAlerts);
    server.use(...fake.handlers());
    renderRoute("/", { user: demoPersonas.cora });
    await waitFor(() => {
      expect(alertsLink()).toHaveAccessibleName(/\(5 open/);
    });
    const connection = onlyConnection();
    await act(async () => {
      connection.connect();
      await Promise.resolve();
    });
    expect(getLiveConnectionState()).toBe("connected");
    // The counter's next poll is computed after a fetch: a push refetches it.
    act(() => {
      connection.emit("alertChanged", {
        change: "acknowledged",
        alertId: alertId(5),
        caseId: "case-1",
        severity: "high",
      });
    });
    // Nothing on screen changes, so wait on the request count (vi.waitFor advances the fake interval timers too).
    await vi.waitFor(() => {
      expect(fake.summaryRequests).toBe(2);
    });

    // A colleague's change: no push for it, and no poll within 30 seconds.
    fake.changeElsewhere(alertId(5), { status: "acknowledged" });
    await act(() => vi.advanceTimersByTimeAsync(30_000));
    expect(fake.summaryRequests).toBe(2);

    // Its push refreshes the counter at once.
    act(() => {
      connection.emit("alertChanged", {
        change: "acknowledged",
        alertId: alertId(5),
        caseId: "case-1",
        severity: "high",
      });
    });
    await waitFor(() => {
      expect(alertsLink()).toHaveAccessibleName(/\(4 open/);
    });
  });

  it("opens the toast's link with the router", async () => {
    vi.spyOn(toast, "error");
    const { router } = renderRoute("/", { user: demoPersonas.cora });
    await screen.findByRole("navigation", { name: "Main" });
    const connection = onlyConnection();

    act(() => {
      connection.emit("alertChanged", {
        change: "raised",
        alertId: "a-9",
        caseId: "case-9",
        severity: "critical",
      });
    });
    const action = vi.mocked(toast.error).mock.calls[0]?.[1]?.action as
      { onClick: () => void } | undefined;
    act(() => {
      action?.onClick();
    });

    await waitFor(() => {
      expect(router.state.location.pathname).toBe("/alerts");
    });
    expect(router.state.location.search).toEqual({ caseId: "case-9" });
  });
});

describe("toasts under reduced motion", () => {
  it("rely on sonner's stylesheet, which turns its transitions and animations off", async () => {
    // Sonner injects its stylesheet on import; this pins the rule the app relies on, so an update that dropped it
    // would fail here rather than animate for users who asked for less motion.
    await import("sonner");
    const css = Array.from(document.head.querySelectorAll("style"))
      .map((style) => style.textContent)
      .join("\n");

    expect(css).toMatch(
      /@media \(prefers-reduced-motion\)\{[^}]*\[data-sonner-toast\][^}]*\{transition:none!important;animation:none!important\}/,
    );
  });
});
