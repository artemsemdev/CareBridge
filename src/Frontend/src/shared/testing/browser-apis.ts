import { vi } from "vitest";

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
 * Adds the layout APIs that Radix UI and cmdk call and jsdom lacks (`ResizeObserver`, `scrollIntoView`, pointer
 * capture), as no-ops: jsdom has no layout, so there is nothing for them to do. Call it in a `beforeEach`.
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
  const element = Element.prototype as Partial<Element>;
  element.scrollIntoView ??= () => undefined;
  element.hasPointerCapture ??= () => false;
  element.releasePointerCapture ??= () => undefined;
}
