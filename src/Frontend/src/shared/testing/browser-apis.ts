import { vi } from "vitest";
import type { Mock } from "vitest";

/** A controllable `window.matchMedia`: `setMatches` changes the answer and notifies the listeners, like a real query. */
export interface MatchMediaStub {
  setMatches: (matches: (query: string) => boolean) => void;
}

/**
 * Replaces `window.matchMedia`, which jsdom does not implement, for the current test (Vitest's `unstubGlobals` removes
 * it afterwards). By default no query matches: a light system theme and a desktop viewport.
 */
export function stubMatchMedia(
  initial: (query: string) => boolean = () => false,
): MatchMediaStub {
  let matches = initial;
  const listeners = new Set<() => void>();
  vi.stubGlobal("matchMedia", (query: string) => ({
    get matches() {
      return matches(query);
    },
    media: query,
    onchange: null,
    addEventListener: (_type: string, listener: () => void) => {
      listeners.add(listener);
    },
    removeEventListener: (_type: string, listener: () => void) => {
      listeners.delete(listener);
    },
    addListener: (listener: () => void) => {
      listeners.add(listener);
    },
    removeListener: (listener: () => void) => {
      listeners.delete(listener);
    },
    dispatchEvent: () => true,
  }));
  return {
    setMatches(next) {
      matches = next;
      for (const listener of listeners) {
        listener();
      }
    },
  };
}

/**
 * Replaces `window.location` for the current test with a copy whose `assign` (and `replace`, `reload`) only records
 * the call, and returns the `assign` mock. jsdom cannot navigate, and its `location` cannot be spied on (its members
 * are not configurable), so the sign-in and sign-out redirects (`window.location.assign`) are checked through this:
 * `expect(assign).toHaveBeenCalledWith("/bff/login?returnUrl=%2Fcases")`. Vitest's `unstubGlobals` restores it.
 */
export function stubLocationAssign(): Mock<(url: string | URL) => void> {
  const real = window.location;
  const assign = vi.fn<(url: string | URL) => void>();
  vi.stubGlobal("location", {
    href: real.href,
    origin: real.origin,
    protocol: real.protocol,
    host: real.host,
    hostname: real.hostname,
    port: real.port,
    pathname: real.pathname,
    search: real.search,
    hash: real.hash,
    assign,
    replace: vi.fn(),
    reload: vi.fn(),
    toString: () => real.href,
  });
  return assign;
}

/**
 * Adds the layout APIs that Radix UI, cmdk and the router call and jsdom lacks (`ResizeObserver`, `scrollIntoView`,
 * pointer capture, `window.scrollTo`), as no-ops: jsdom has no layout, so there is nothing for them to do. Call it in
 * a `beforeEach`.
 */
export function stubLayoutApis(): void {
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe() {
        // No layout in jsdom: nothing ever resizes.
      }
      unobserve() {
        // See observe.
      }
      disconnect() {
        // See observe.
      }
    },
  );
  // The router (#54) scrolls to the top after a navigation; jsdom only logs "Not implemented".
  vi.stubGlobal("scrollTo", () => undefined);
  const element = Element.prototype as Partial<Element>;
  element.scrollIntoView ??= () => undefined;
  element.hasPointerCapture ??= () => false;
  element.releasePointerCapture ??= () => undefined;
}
