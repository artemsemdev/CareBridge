// Test-only: a stand-in for the SignalR hub connection, so no unit test opens a real connection.
import type { LiveConnection } from "@/shared/live/hub-connection";

type Handler = (...args: unknown[]) => unknown;

/**
 * A fake `HubConnection` with the shape the live updates hook uses. `start()` stays pending until the test settles it
 * (`connect()`, `failStart()`), so by default a signed-in shell has no live connection and polls as without one; `emit`
 * calls the handlers registered with `on`, as the hub would; `dropAndReconnect`, `reconnected` and `close` drive the
 * lifecycle callbacks.
 */
export class FakeLiveConnection implements LiveConnection {
  readonly handlers = new Map<string, Handler[]>();
  startCalls = 0;
  stopCalls = 0;
  private pendingStart:
    { resolve: () => void; reject: (error: Error) => void } | undefined;
  private readonly closeCallbacks: ((error?: Error) => void)[] = [];
  private readonly reconnectingCallbacks: ((error?: Error) => void)[] = [];
  private readonly reconnectedCallbacks: ((connectionId?: string) => void)[] =
    [];

  /** Completes the pending `start()`: the connection is up. */
  connect(): void {
    this.settle().resolve();
  }

  /** Fails the pending `start()`: the hub is unreachable. */
  failStart(): void {
    this.settle().reject(new Error("The hub is unreachable."));
  }

  /** `true` while a `start()` waits for `connect()` or `failStart()`. */
  get starting(): boolean {
    return this.pendingStart !== undefined;
  }

  private settle() {
    const pending = this.pendingStart;
    if (pending === undefined) {
      throw new Error("No start() is pending.");
    }
    this.pendingStart = undefined;
    return pending;
  }

  on(methodName: string, newMethod: Handler): void {
    const list = this.handlers.get(methodName.toLowerCase()) ?? [];
    list.push(newMethod);
    this.handlers.set(methodName.toLowerCase(), list);
  }

  onclose(callback: (error?: Error) => void): void {
    this.closeCallbacks.push(callback);
  }

  onreconnecting(callback: (error?: Error) => void): void {
    this.reconnectingCallbacks.push(callback);
  }

  onreconnected(callback: (connectionId?: string) => void): void {
    this.reconnectedCallbacks.push(callback);
  }

  start(): Promise<void> {
    this.startCalls += 1;
    return new Promise<void>((resolve, reject) => {
      this.pendingStart = { resolve, reject };
    });
  }

  stop(): Promise<void> {
    this.stopCalls += 1;
    return Promise.resolve();
  }

  /** Calls the client method `methodName` with `payload`, as a push from the hub. */
  emit(methodName: string, payload: unknown): void {
    for (const handler of this.handlers.get(methodName.toLowerCase()) ?? []) {
      void handler(payload);
    }
  }

  /** The connection dropped: SignalR's automatic reconnect starts. */
  dropAndReconnect(): void {
    for (const callback of this.reconnectingCallbacks) {
      callback(new Error("The connection dropped."));
    }
  }

  /** The automatic reconnect succeeded. */
  reconnected(): void {
    for (const callback of this.reconnectedCallbacks) {
      callback("connection-2");
    }
  }

  /** The connection closed for good (for example the server closed it when the session expired). */
  close(error?: Error): void {
    for (const callback of this.closeCallbacks) {
      callback(error);
    }
  }
}

/** The fake connections the factory created, newest last. */
export const createdLiveConnections: FakeLiveConnection[] = [];

/** A factory for `liveConnectionFactory.create` that records each fake it creates. */
export function createFakeLiveConnection(): FakeLiveConnection {
  const connection = new FakeLiveConnection();
  createdLiveConnections.push(connection);
  return connection;
}
