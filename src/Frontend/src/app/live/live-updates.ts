import type { QueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { invalidateNewTask, invalidateTasks } from "@/features/coordination";
import { invalidateInsights } from "@/features/insights";
import { invalidateAlerts, isOwnObservation } from "@/features/monitoring";
import {
  invalidateNotifications,
  notificationQueryOptions,
} from "@/features/notifications";
import { isLocalUrl } from "@/shared/auth/session";
import {
  liveMethods,
  nextLiveRetryDelay,
  parseAlertChanged,
  parseNotificationReceived,
  parseTaskChanged,
  setLiveConnectionState,
} from "@/shared/live";
import type { AlertChangedEvent, LiveConnection } from "@/shared/live";

export interface LiveUpdatesOptions {
  queryClient: QueryClient;
  /** A connection that has not been started (`liveConnectionFactory.create()`). */
  connection: LiveConnection;
  /** Opens an address of the SPA with the router: the toasts' "View" actions. */
  navigate: (href: string) => void;
  /** Runs `callback` after `delay` ms and returns how to cancel it. `setTimeout` outside the tests. */
  schedule?: (callback: () => void, delay: number) => () => void;
}

function scheduleWithTimeout(callback: () => void, delay: number) {
  const timer = setTimeout(callback, delay);
  return () => {
    clearTimeout(timer);
  };
}

/** The toast id of an alert: the alert's own toast and the notification about it share it, so they show as one. */
export function alertToastId(alertId: string): string {
  return `alert:${alertId}`;
}

/**
 * Pushes of one feature within this window share their refetches: the first refetches at once, the others together at
 * the end of the window. A burst of alerts (several rules on one reading, a busy ward) then costs every open tab two
 * refetches of the alerts, the inbox count and the tasks counter rather than one per push, which keeps a user with
 * several tabs within the BFF's rate limit (300 requests a minute).
 */
export const liveRefetchWindowMs = 1_000;

/**
 * After an alert or task push, the dashboard's figures (insights, #87) are read again after each of these delays.
 * Insights consumes the same event on its own subscription and projects it, so it may count the change a moment after
 * the BFF pushed it: the first read catches the usual case, the second a slower projection. Pushes while a read is
 * pending join it, so a burst costs two reads at most.
 */
export const insightsRefreshDelaysMs = [2_000, 10_000] as const;

/** The severities whose new alerts are toasted; the others only update the lists and counters. */
const toastedSeverities: ReadonlySet<AlertChangedEvent["severity"]> = new Set([
  "critical",
  "high",
]);

/**
 * Connects the SPA to the BFF's live hub (#81) and keeps the caches current until the returned function is called:
 *
 * - Every push invalidates its feature's queries through the feature's own helper (`alertChanged` the alerts,
 *   `notificationReceived` the notifications, `taskChanged` the tasks), and the screens refetch what they show. The
 *   pushes carry ids only; the data always comes from the APIs. A burst of one feature's pushes refetches twice, not
 *   once per push (`liveRefetchWindowMs`). Alert and task pushes also invalidate the dashboard's figures (insights,
 *   #87) a moment later, twice (`insightsRefreshDelaysMs`): insights may count the change after the push arrives.
 * - After a reconnect, or a start that follows a failure, everything is invalidated: pushes sent while the
 *   connection was down are lost.
 * - The first start, and a restart after the server closed the connection, are retried with the same back-off as
 *   SignalR's automatic reconnect, without end. The state store follows (`connected`, `reconnecting`,
 *   `disconnected`), and when the connection drops the alert queries are refetched so that they poll every 30 s again.
 * - Toasts: a new critical or high-severity alert, unless the user's own reading raised it; each notification sent to
 *   the user, with its subject and text read from the API.
 */
export function startLiveUpdates({
  queryClient,
  connection,
  navigate,
  schedule = scheduleWithTimeout,
}: LiveUpdatesOptions): () => void {
  let stopped = false;
  let connectedBefore = false;
  let failedSinceConnected = false;
  let retries = 0;
  let cancelRetry: (() => void) | undefined;
  const ownAlerts = new Set<string>();
  const cancelTrailing = new Set<() => void>();

  /** `invalidate`, at most once per `liveRefetchWindowMs`: a push within the window joins one trailing refetch. */
  function coalesced(invalidate: (client: QueryClient) => Promise<void>) {
    let lastRun = Number.NEGATIVE_INFINITY;
    let trailing: (() => void) | undefined;
    const run = () => {
      lastRun = Date.now();
      void invalidate(queryClient);
    };
    return () => {
      if (trailing !== undefined) {
        return;
      }
      const wait = lastRun + liveRefetchWindowMs - Date.now();
      if (wait <= 0) {
        run();
        return;
      }
      const cancel = schedule(() => {
        cancelTrailing.delete(cancel);
        trailing = undefined;
        run();
      }, wait);
      trailing = cancel;
      cancelTrailing.add(cancel);
    };
  }

  /** `invalidate` after each of `delays` ms from a push; a push while a delay is pending joins it. */
  function delayed(
    invalidate: (client: QueryClient) => Promise<void>,
    delays: readonly number[],
  ) {
    const pending = new Set<number>();
    return () => {
      for (const delay of delays) {
        if (pending.has(delay)) {
          continue;
        }
        pending.add(delay);
        const cancel = schedule(() => {
          cancelTrailing.delete(cancel);
          pending.delete(delay);
          void invalidate(queryClient);
        }, delay);
        cancelTrailing.add(cancel);
      }
    };
  }

  const refetchAlerts = coalesced(invalidateAlerts);
  const refetchNotifications = coalesced(invalidateNotifications);
  const refetchTasks = coalesced(invalidateTasks);
  const refetchNewTask = coalesced(invalidateNewTask);
  const refetchInsights = delayed(invalidateInsights, insightsRefreshDelaysMs);

  const refreshAll = () =>
    Promise.all([
      invalidateAlerts(queryClient),
      invalidateNotifications(queryClient),
      invalidateTasks(queryClient),
      invalidateInsights(queryClient),
    ]);

  function onAlertChanged(payload: unknown) {
    const event = parseAlertChanged(payload);
    if (event === undefined) {
      return;
    }
    refetchAlerts();
    refetchInsights();
    if (event.change !== "raised") {
      return;
    }
    if (
      event.observationId !== undefined &&
      isOwnObservation(event.observationId)
    ) {
      // The user's own reading: the record form already said it is abnormal.
      ownAlerts.add(event.alertId);
      return;
    }
    if (!toastedSeverities.has(event.severity)) {
      return;
    }
    const critical = event.severity === "critical";
    (critical ? toast.error : toast.warning)(
      critical ? "Critical alert raised" : "High-severity alert raised",
      {
        id: alertToastId(event.alertId),
        description: "A case needs triage. Open its alerts to review it.",
        action: {
          label: "View",
          onClick: () => {
            navigate(`/alerts?caseId=${encodeURIComponent(event.caseId)}`);
          },
        },
      },
    );
  }

  async function onNotificationReceived(payload: unknown) {
    const event = parseNotificationReceived(payload);
    if (event === undefined) {
      return;
    }
    refetchNotifications();
    if (event.alertId !== undefined && ownAlerts.has(event.alertId)) {
      return;
    }
    let notification;
    try {
      notification = await queryClient.query(
        notificationQueryOptions(event.notificationId),
      );
    } catch {
      // The inbox still has it; a toast without its text would say nothing.
      return;
    }
    if (stopped) {
      return;
    }
    const { link } = notification;
    toast.info(notification.subject, {
      id:
        event.alertId === undefined
          ? `notification:${event.notificationId}`
          : alertToastId(event.alertId),
      description: notification.body,
      action: isLocalUrl(link)
        ? {
            label: "View",
            onClick: () => {
              navigate(link);
            },
          }
        : undefined,
    });
  }

  function onTaskChanged(payload: unknown) {
    const event = parseTaskChanged(payload);
    if (event === undefined) {
      return;
    }
    // A new task is unassigned: it changes the lists, never the user's own counters.
    if (event.change === "created") {
      refetchNewTask();
    } else {
      refetchTasks();
    }
    refetchInsights();
  }

  function connectionLost() {
    setLiveConnectionState("reconnecting");
    // Refetching the polled queries applies the 30-second fallback interval at once.
    void invalidateAlerts(queryClient);
  }

  async function attempt() {
    cancelRetry = undefined;
    try {
      await connection.start();
    } catch {
      if (!stopped) {
        failedSinceConnected = true;
        retry();
      }
      return;
    }
    if (stopped) {
      return;
    }
    const missedPushes = connectedBefore || failedSinceConnected;
    connectedBefore = true;
    failedSinceConnected = false;
    retries = 0;
    setLiveConnectionState("connected");
    if (missedPushes) {
      void refreshAll();
    }
  }

  /** Schedules the next attempt: at once the first time, then with the growing back-off. */
  function retry() {
    setLiveConnectionState("reconnecting");
    const delay = nextLiveRetryDelay(retries);
    retries += 1;
    cancelRetry = schedule(() => {
      void attempt();
    }, delay);
  }

  connection.on(liveMethods.alertChanged, onAlertChanged);
  connection.on(liveMethods.notificationReceived, (payload: unknown) => {
    void onNotificationReceived(payload);
  });
  connection.on(liveMethods.taskChanged, onTaskChanged);
  connection.onreconnecting(() => {
    if (!stopped) {
      connectionLost();
    }
  });
  connection.onreconnected(() => {
    if (!stopped) {
      setLiveConnectionState("connected");
      void refreshAll();
    }
  });
  connection.onclose(() => {
    // SignalR gave up or the server closed the connection (an expired session): start again, which signs the new
    // connection in with the current session, or fails until the user signs in again.
    if (!stopped) {
      connectionLost();
      retries = 0;
      retry();
    }
  });

  void attempt();

  return () => {
    stopped = true;
    cancelRetry?.();
    for (const cancel of cancelTrailing) {
      cancel();
    }
    setLiveConnectionState("disconnected");
    connection.stop().catch(() => undefined);
  };
}
