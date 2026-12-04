// The live connection to the BFF's hub (#81): the payload contract, the connection and its state. The hook that wires
// it to the features' caches is the app's (src/app/live), because it composes several features.
export {
  createLiveConnection,
  liveConnectionFactory,
  liveRetryDelays,
  liveRetryJitter,
  liveRetryPolicy,
  nextLiveRetryDelay,
} from "@/shared/live/hub-connection";
export type { LiveConnection } from "@/shared/live/hub-connection";
export {
  getLiveConnectionState,
  liveRefetchInterval,
  liveSafetyNetInterval,
  setLiveConnectionState,
  subscribeLiveConnectionState,
  useLiveConnectionState,
} from "@/shared/live/connection-state";
export type { LiveConnectionState } from "@/shared/live/connection-state";
export {
  liveHubPath,
  liveMethods,
  parseAlertChanged,
  parseNotificationReceived,
  parseTaskChanged,
} from "@/shared/live/live-events";
export type {
  AlertChangedEvent,
  NotificationReceivedEvent,
  TaskChangedEvent,
} from "@/shared/live/live-events";
