import { useSyncExternalStore } from "react";

/**
 * Whether the queue's single-character shortcuts (`j`, `k`, `x`, `a`, `r`, `?`, Shift+A) are on. WCAG 2.1.4 (character
 * key shortcuts): a speech-input user who dictates while the focus is outside a field would otherwise trigger them by
 * accident, so they can be turned off in the shortcuts dialog. The keys that are not characters (the arrows, Home, End,
 * Enter, Space and Escape on a row) stay on. Kept between visits in `localStorage`; on by default.
 */
const storageKey = "carebridge.alert-queue.character-shortcuts";
const listeners = new Set<() => void>();
/** The choice when the browser offers no storage (blocked by its privacy settings): kept until the page reloads. */
let fallback = true;

function storage(): Storage | null {
  try {
    return window.localStorage;
  } catch {
    return null;
  }
}

/** True unless the user turned the single-character shortcuts off. */
export function characterShortcutsEnabled(): boolean {
  const kept = storage();
  return kept === null ? fallback : kept.getItem(storageKey) !== "off";
}

export function setCharacterShortcutsEnabled(enabled: boolean): void {
  fallback = enabled;
  try {
    if (enabled) {
      storage()?.removeItem(storageKey);
    } else {
      storage()?.setItem(storageKey, "off");
    }
  } catch {
    // Storage full: the choice is not kept.
  }
  for (const listener of listeners) {
    listener();
  }
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** The preference, re-rendering when it changes. */
export function useCharacterShortcutsEnabled(): boolean {
  return useSyncExternalStore(subscribe, characterShortcutsEnabled, () => true);
}

/** A key that types a character (a letter, digit, punctuation or symbol), which WCAG 2.1.4 is about. */
export function isCharacterKey(key: string): boolean {
  return key.length === 1 && key !== " ";
}
