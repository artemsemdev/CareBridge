import { expect } from "@playwright/test";
import type { Page, WebSocket } from "@playwright/test";

/** The BFF's live hub (src/Bff/CareBridge.Bff/README.md, "Live updates", #81). */
export const liveHubPath = "/bff/hubs/live";

/**
 * Waits for the SPA's live connection: a WebSocket to the BFF's hub that has received the SignalR handshake's answer.
 * Call it before the navigation that opens the app, and await it after.
 */
export function waitForLiveConnection(page: Page): Promise<WebSocket> {
  return (async () => {
    const socket = await page.waitForEvent("websocket", {
      predicate: (ws) => new URL(ws.url()).pathname === liveHubPath,
      timeout: 30_000,
    });
    // The first frame the server sends is the handshake response: the hub accepted the connection.
    await socket.waitForEvent("framereceived", { timeout: 30_000 });
    expect(socket.isClosed()).toBe(false);
    return socket;
  })();
}

/**
 * Records, in the page, the time (`Date.now()`, the browser's wall clock) at which an element matching `selector`
 * whose text contains `text` first appears. A `MutationObserver` reacts to the DOM change itself, so the time does not
 * depend on how often a test polls.
 */
export async function recordFirstAppearance(
  page: Page,
  selector: string,
  text: string,
): Promise<void> {
  await page.evaluate(
    ({ selector, text }) => {
      const seen = () =>
        [...document.querySelectorAll(selector)].some((element) =>
          element.textContent.includes(text),
        );
      const record = () => {
        if (
          document.documentElement.dataset.e2eSeenAt === undefined &&
          seen()
        ) {
          document.documentElement.dataset.e2eSeenAt = String(Date.now());
        }
      };
      new MutationObserver(record).observe(document.body, {
        childList: true,
        subtree: true,
        characterData: true,
      });
      record();
    },
    { selector, text },
  );
}

/** The time `recordFirstAppearance` recorded, in milliseconds since the epoch. */
export async function firstAppearance(page: Page): Promise<number> {
  const seenAt = await page.evaluate(
    () => document.documentElement.dataset.e2eSeenAt,
  );
  expect(seenAt, "the element appeared").toBeDefined();
  return Number(seenAt);
}
