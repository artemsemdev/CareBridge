import { waitFor } from "@testing-library/react";
import { http } from "msw";
import { toast } from "sonner";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  alertToastId,
  insightsRefreshDelaysMs,
  liveRefetchWindowMs,
  startLiveUpdates,
} from "@/app/live/live-updates";
import { markOwnObservation } from "@/features/monitoring";
import { notificationsExamples } from "@/shared/api/generated/testing/notifications.handlers";
import { problemResponse } from "@/shared/api/testing/bff";
import { getLiveConnectionState } from "@/shared/live";
import { FakeLiveConnection } from "@/shared/live/testing/fake-live-connection";
import { createTestQueryClient, server } from "@/test";

const alertKeys = ["monitoring", "alerts"];
const notificationKeys = ["notifications", "notifications"];
const taskKeys = ["coordination", "tasks"];
const insightsKeys = ["insights"];

function raised(severity: string, extra: Record<string, unknown> = {}) {
  return {
    change: "raised",
    alertId: `alert-${severity}`,
    caseId: "case-1",
    severity,
    ...extra,
  };
}

function setUp() {
  const queryClient = createTestQueryClient();
  const invalidate = vi.spyOn(queryClient, "invalidateQueries");
  const connection = new FakeLiveConnection();
  const navigate = vi.fn();
  const scheduled: { callback: () => void; delay: number }[] = [];
  const cancel = vi.fn();
  const stop = startLiveUpdates({
    queryClient,
    connection,
    navigate,
    schedule: (callback, delay) => {
      scheduled.push({ callback, delay });
      return cancel;
    },
  });
  const invalidated = () =>
    invalidate.mock.calls.map(([filters]) => filters?.queryKey);
  /** The trailing refetches of the features' windows, without the dashboard's later reads (`insightsRefreshDelaysMs`). */
  const trailing = () =>
    scheduled.filter(({ delay }) => delay <= liveRefetchWindowMs);
  return {
    queryClient,
    connection,
    navigate,
    scheduled,
    cancel,
    stop,
    invalidate,
    invalidated,
    trailing,
  };
}

let stopLive: (() => void) | undefined;

function started() {
  const live = setUp();
  stopLive = live.stop;
  return live;
}

beforeEach(() => {
  vi.spyOn(toast, "error");
  vi.spyOn(toast, "warning");
  vi.spyOn(toast, "info");
});

afterEach(() => {
  stopLive?.();
  stopLive = undefined;
});

describe("pushes invalidate their feature's queries", () => {
  it.each([
    ["alertChanged", raised("low"), alertKeys],
    [
      "notificationReceived",
      { notificationId: notificationsExamples.GetNotification.id },
      notificationKeys,
    ],
    [
      "taskChanged",
      { change: "created", taskId: "t-1", caseId: "case-1" },
      taskKeys,
    ],
  ])("%s invalidates %j", async (method, payload, key) => {
    const live = started();
    live.connection.connect();

    live.connection.emit(method, payload);

    await waitFor(() => {
      expect(live.invalidated()).toContainEqual(key);
    });
    expect(live.invalidated()).toHaveLength(1);
  });

  it("refetches a burst of one feature's pushes twice: at once, then once at the end of the window", () => {
    const live = started();
    live.connection.connect();
    const created = (taskId: string) => ({
      change: "created",
      taskId,
      caseId: "case-1",
    });

    live.connection.emit("taskChanged", created("t-1"));
    live.connection.emit("taskChanged", created("t-2"));
    live.connection.emit("taskChanged", created("t-3"));
    // Another feature's push is not held back by the tasks' window.
    live.connection.emit("alertChanged", raised("low"));

    expect(live.invalidated()).toEqual([taskKeys, alertKeys]);
    expect(live.trailing()).toHaveLength(1);
    expect(live.trailing()[0]?.delay).toBeGreaterThan(0);

    live.trailing()[0]?.callback();

    expect(live.invalidated()).toEqual([taskKeys, alertKeys, taskKeys]);
  });

  it("refetches the user's own task counters for a changed task, not for a new one", () => {
    const live = started();
    live.connection.connect();
    const filters = () => live.invalidate.mock.calls.map(([filter]) => filter);

    live.connection.emit("taskChanged", {
      change: "created",
      taskId: "t-1",
      caseId: "case-1",
    });
    live.connection.emit("taskChanged", {
      change: "statusChanged",
      taskId: "t-2",
      caseId: "case-1",
      status: "inProgress",
    });

    expect(filters()).toHaveLength(2);
    expect(filters()[0]?.predicate).toBeTypeOf("function");
    expect(filters()[1]?.predicate).toBeUndefined();
  });

  it("cancels a pending trailing refetch when it stops", () => {
    const live = started();
    live.connection.connect();
    live.connection.emit("alertChanged", raised("low"));
    live.connection.emit("alertChanged", raised("medium"));
    expect(live.trailing()).toHaveLength(1);

    live.stop();

    expect(live.cancel).toHaveBeenCalled();
  });

  it("reads the dashboard's figures again 2 and 10 seconds after alert and task pushes, twice per burst", () => {
    const live = started();
    live.connection.connect();

    live.connection.emit("alertChanged", raised("low"));
    live.connection.emit("taskChanged", {
      change: "created",
      taskId: "t-1",
      caseId: "case-1",
    });
    live.connection.emit("alertChanged", raised("high"));

    // Insights counts the change after its own subscription delivers it: nothing at once.
    expect(live.invalidated()).not.toContainEqual(insightsKeys);
    const later = live.scheduled.filter(
      ({ delay }) => delay > liveRefetchWindowMs,
    );
    expect(later.map(({ delay }) => delay)).toEqual([
      ...insightsRefreshDelaysMs,
    ]);

    for (const { callback } of later) {
      callback();
    }
    expect(live.invalidated().filter((key) => key?.[0] === "insights")).toEqual(
      [insightsKeys, insightsKeys],
    );

    // A push after those reads starts the next pair.
    live.connection.emit("taskChanged", {
      change: "statusChanged",
      taskId: "t-1",
      caseId: "case-1",
      status: "inProgress",
    });
    expect(
      live.scheduled.filter(({ delay }) => delay > liveRefetchWindowMs),
    ).toHaveLength(4);
  });

  it("does not read the dashboard's figures again for a notification", () => {
    const live = started();
    live.connection.connect();

    live.connection.emit("notificationReceived", {
      notificationId: notificationsExamples.GetNotification.id,
    });

    expect(live.scheduled).toHaveLength(0);
  });

  it.each([
    ["alertChanged", { change: "raised", alertId: "a-1" }],
    ["notificationReceived", { alertId: "a-1" }],
    ["taskChanged", { change: "archived", taskId: "t-1", caseId: "c-1" }],
  ])("ignores a malformed %s", (method, payload) => {
    const live = started();

    live.connection.emit(method, payload);

    expect(live.invalidate).not.toHaveBeenCalled();
    expect(toast.info).not.toHaveBeenCalled();
  });
});

describe("toasts", () => {
  it("toasts a new critical alert, with a link to its case's alerts", () => {
    const live = started();

    live.connection.emit("alertChanged", raised("critical"));

    expect(toast.error).toHaveBeenCalledWith(
      "Critical alert raised",
      expect.objectContaining({ id: alertToastId("alert-critical") }),
    );
    const options = vi.mocked(toast.error).mock.calls[0]?.[1];
    const action = options?.action as { onClick: () => void } | undefined;
    action?.onClick();
    expect(live.navigate).toHaveBeenCalledWith("/alerts?caseId=case-1");
  });

  it("toasts a new high-severity alert as a warning", () => {
    const live = started();

    live.connection.emit("alertChanged", raised("high"));

    expect(toast.warning).toHaveBeenCalledWith(
      "High-severity alert raised",
      expect.objectContaining({ id: "alert:alert-high" }),
    );
  });

  it.each([
    ["a medium alert", raised("medium")],
    ["a low alert", raised("low")],
    [
      "an acknowledged critical alert",
      { ...raised("critical"), change: "acknowledged" },
    ],
    [
      "an escalated critical alert",
      { ...raised("critical"), change: "escalated" },
    ],
  ])("does not toast %s", (_name, payload) => {
    const live = started();

    live.connection.emit("alertChanged", payload);

    expect(toast.error).not.toHaveBeenCalled();
    expect(toast.warning).not.toHaveBeenCalled();
    expect(live.invalidated()).toEqual([alertKeys]);
  });

  it("does not toast the alert of the user's own reading, nor the notification about it", async () => {
    markOwnObservation("observation-own");
    const live = started();

    live.connection.emit(
      "alertChanged",
      raised("critical", {
        alertId: notificationsExamples.GetNotification.alertId,
        observationId: "observation-own",
      }),
    );
    live.connection.emit("notificationReceived", {
      notificationId: notificationsExamples.GetNotification.id,
      alertId: notificationsExamples.GetNotification.alertId,
    });

    await waitFor(() => {
      expect(live.invalidated()).toContainEqual(notificationKeys);
    });
    expect(toast.error).not.toHaveBeenCalled();
    expect(toast.info).not.toHaveBeenCalled();
    expect(live.invalidated()).toContainEqual(alertKeys);
  });

  it("toasts another user's reading's alert", () => {
    const live = started();

    live.connection.emit(
      "alertChanged",
      raised("critical", { observationId: "observation-of-someone-else" }),
    );

    expect(toast.error).toHaveBeenCalledOnce();
  });

  it("toasts a notification with its subject and text from the API, as one toast with its alert's", async () => {
    const example = notificationsExamples.GetNotification;
    const live = started();

    live.connection.emit("notificationReceived", {
      notificationId: example.id,
      alertId: example.alertId,
      caseId: example.caseId,
    });

    await waitFor(() => {
      expect(toast.info).toHaveBeenCalledWith(
        example.subject,
        expect.objectContaining({
          id: alertToastId(example.alertId),
          description: example.body,
        }),
      );
    });
    const action = vi.mocked(toast.info).mock.calls[0]?.[1]?.action as
      { onClick: () => void } | undefined;
    action?.onClick();
    expect(live.navigate).toHaveBeenCalledWith(example.link);
  });

  it("gives a notification without an alert a toast of its own, and no action for a link to another site", async () => {
    server.use(
      http.get("/api/notifications/v1/notifications/:id", () =>
        Response.json({
          ...notificationsExamples.GetNotification,
          link: "https://elsewhere.example/alerts",
        }),
      ),
    );
    const live = started();

    live.connection.emit("notificationReceived", { notificationId: "n-2" });

    await waitFor(() => {
      expect(toast.info).toHaveBeenCalledWith(
        notificationsExamples.GetNotification.subject,
        expect.objectContaining({
          id: "notification:n-2",
          action: undefined,
        }),
      );
    });
    expect(live.navigate).not.toHaveBeenCalled();
  });

  it("does not toast a notification it cannot read", async () => {
    server.use(
      http.get("/api/notifications/v1/notifications/:id", () =>
        problemResponse(404, { title: "Not Found" }),
      ),
    );
    const live = started();

    live.connection.emit("notificationReceived", { notificationId: "gone" });

    await waitFor(() => {
      expect(live.invalidated()).toContainEqual(notificationKeys);
    });
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(toast.info).not.toHaveBeenCalled();
  });

  it("does not toast a notification that arrives after the stop", async () => {
    const live = setUp();

    live.connection.emit("notificationReceived", { notificationId: "late" });
    live.stop();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(toast.info).not.toHaveBeenCalled();
  });
});

describe("the connection", () => {
  it("is connected once started, and invalidates nothing then", async () => {
    const live = started();
    expect(live.connection.startCalls).toBe(1);
    expect(getLiveConnectionState()).toBe("disconnected");

    live.connection.connect();

    await waitFor(() => {
      expect(getLiveConnectionState()).toBe("connected");
    });
    expect(live.invalidate).not.toHaveBeenCalled();
  });

  it("polls again while reconnecting, and reads everything again once reconnected", async () => {
    const live = started();
    live.connection.connect();
    await waitFor(() => {
      expect(getLiveConnectionState()).toBe("connected");
    });

    live.connection.dropAndReconnect();
    expect(getLiveConnectionState()).toBe("reconnecting");
    expect(live.invalidated()).toEqual([alertKeys]);

    live.connection.reconnected();
    expect(getLiveConnectionState()).toBe("connected");
    expect(live.invalidated()).toEqual([
      alertKeys,
      alertKeys,
      notificationKeys,
      taskKeys,
      insightsKeys,
    ]);
  });

  it("retries a failed start with the back-off, then reads everything again", async () => {
    const live = started();

    live.connection.failStart();
    await waitFor(() => {
      expect(live.scheduled).toHaveLength(1);
    });
    expect(live.scheduled[0]?.delay).toBe(0);
    expect(getLiveConnectionState()).toBe("reconnecting");

    live.scheduled[0]?.callback();
    live.connection.failStart();
    await waitFor(() => {
      expect(live.scheduled).toHaveLength(2);
    });
    const second = live.scheduled[1]?.delay ?? 0;
    expect(second).toBeGreaterThanOrEqual(1_600);
    expect(second).toBeLessThanOrEqual(2_400);

    live.scheduled[1]?.callback();
    live.connection.connect();
    await waitFor(() => {
      expect(getLiveConnectionState()).toBe("connected");
    });
    expect(live.invalidated()).toEqual([
      alertKeys,
      notificationKeys,
      taskKeys,
      insightsKeys,
    ]);
    expect(live.connection.startCalls).toBe(3);
  });

  it("starts again when the server closes the connection", async () => {
    const live = started();
    live.connection.connect();
    await waitFor(() => {
      expect(getLiveConnectionState()).toBe("connected");
    });

    live.connection.close(new Error("The session expired."));

    expect(getLiveConnectionState()).toBe("reconnecting");
    expect(live.scheduled).toHaveLength(1);
    live.scheduled[0]?.callback();
    live.connection.connect();
    await waitFor(() => {
      expect(getLiveConnectionState()).toBe("connected");
    });
    expect(live.invalidated()).toEqual([
      alertKeys,
      alertKeys,
      notificationKeys,
      taskKeys,
      insightsKeys,
    ]);
  });

  it("stops: the connection, the pending retry and the state", async () => {
    const live = setUp();
    live.connection.failStart();
    await waitFor(() => {
      expect(live.scheduled).toHaveLength(1);
    });

    live.stop();

    expect(live.cancel).toHaveBeenCalledOnce();
    expect(live.connection.stopCalls).toBe(1);
    expect(getLiveConnectionState()).toBe("disconnected");
    live.connection.close();
    live.connection.dropAndReconnect();
    live.connection.reconnected();
    expect(getLiveConnectionState()).toBe("disconnected");
    expect(live.scheduled).toHaveLength(1);
  });

  it("ignores a start that completes after the stop", async () => {
    const live = setUp();
    live.stop();

    live.connection.connect();

    await new Promise((resolve) => setTimeout(resolve, 10));
    expect(getLiveConnectionState()).toBe("disconnected");
  });

  it("does not retry a start that fails after the stop", async () => {
    const live = setUp();
    live.stop();

    live.connection.failStart();

    await new Promise((resolve) => setTimeout(resolve, 10));
    expect(live.scheduled).toHaveLength(0);
  });
});
