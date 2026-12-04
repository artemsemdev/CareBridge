import {
  HttpTransportType,
  HubConnectionBuilder,
  LogLevel,
} from "@microsoft/signalr";
import type { HubConnection, IRetryPolicy } from "@microsoft/signalr";
import { csrfHeader } from "@/shared/api";
import { liveHubPath } from "@/shared/live/live-events";

/** What the live updates hook uses of a SignalR `HubConnection`; tests pass a fake with the same shape. */
export type LiveConnection = Pick<
  HubConnection,
  "on" | "onclose" | "onreconnecting" | "onreconnected" | "start" | "stop"
>;

/**
 * The back-off between attempts to (re)connect, in milliseconds: at once, then 2, 5, 10 and 30 seconds, and 30
 * seconds from then on, for as long as the page is open. The client never gives up: the BFF or the broker coming back
 * after a restart must bring the pushes back without a reload.
 */
export const liveRetryDelays = [0, 2_000, 5_000, 10_000, 30_000] as const;

/** The jitter on each delay, as a fraction: ±20 %, so the tabs of a restarted BFF do not all come back at once. */
export const liveRetryJitter = 0.2;

/**
 * The delay before attempt `retryCount + 1` (`retryCount` failed attempts so far): `liveRetryDelays`, capped at its
 * last entry, with `liveRetryJitter`. The first retry stays immediate. `random` is `Math.random` outside the tests.
 */
export function nextLiveRetryDelay(
  retryCount: number,
  random: () => number = Math.random,
): number {
  const base =
    liveRetryDelays[Math.min(retryCount, liveRetryDelays.length - 1)] ?? 0;
  const jitter = base * liveRetryJitter * (random() * 2 - 1);
  return Math.round(base + jitter);
}

/** SignalR's automatic reconnect with `nextLiveRetryDelay`; it never returns `null`, so it never stops trying. */
export const liveRetryPolicy: IRetryPolicy = {
  nextRetryDelayInMilliseconds: ({ previousRetryCount }) =>
    nextLiveRetryDelay(previousRetryCount),
};

/**
 * A connection to the BFF's hub (`/bff/hubs/live`), not started:
 *
 * - WebSockets, or long polling where a proxy blocks them. Server-sent events are off on the BFF.
 * - `X-CSRF: 1` on the negotiate request and on every long-polling request, as on every `/bff` call (the browser
 *   cannot add a header to the WebSocket upgrade; the BFF checks its `Origin` instead). The session cookie goes along
 *   (same origin).
 * - Automatic reconnect with `liveRetryPolicy`.
 */
export function createLiveConnection(): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(new URL(liveHubPath, globalThis.location.origin).toString(), {
      transport: HttpTransportType.WebSockets | HttpTransportType.LongPolling,
      headers: { [csrfHeader.name]: csrfHeader.value },
      withCredentials: true,
    })
    .withAutomaticReconnect(liveRetryPolicy)
    .configureLogging(LogLevel.Warning)
    .build();
}

/**
 * The factory the live updates hook uses by default. The unit tests replace `create` with a fake
 * (src/shared/live/testing), so no test opens a real connection.
 */
export const liveConnectionFactory: { create: () => LiveConnection } = {
  create: createLiveConnection,
};
