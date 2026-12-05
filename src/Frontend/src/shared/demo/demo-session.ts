import type { DemoPersonaKey } from "@/shared/demo/persona-profiles";

/**
 * What the demo carries across the full page loads of a sign-in or a sign-out, in `sessionStorage` (this tab only,
 * gone when it closes): that the product tour should start once the persona is signed in, and which persona the
 * switcher signs in after the sign-out. Neither is a credential. Storage that is unavailable (a privacy mode) only
 * turns both off.
 */
const tourKey = "carebridge.demo.tour";
const switchKey = "carebridge.demo.switch-to";

function storage(): Storage | undefined {
  try {
    return globalThis.sessionStorage;
  } catch {
    return undefined;
  }
}

function read(key: string): string | null {
  try {
    return storage()?.getItem(key) ?? null;
  } catch {
    return null;
  }
}

function write(key: string, value: string | null): void {
  try {
    if (value === null) {
      storage()?.removeItem(key);
    } else {
      storage()?.setItem(key, value);
    }
  } catch {
    // Storage is full or blocked: the demo works without the convenience.
  }
}

/** Starts the product tour after the next sign-in (a one-click demo sign-in sets it). */
export function markTourPending(): void {
  write(tourKey, "pending");
}

/** Whether the product tour should start now, after a one-click sign-in. */
export function isTourPending(): boolean {
  return read(tourKey) === "pending";
}

/** The tour has started (or will not): it does not start again on the next page load. */
export function clearTourPending(): void {
  write(tourKey, null);
}

/** The persona switcher: sign this persona in once the sign-out has come back to the landing page. */
export function setPendingPersona(persona: DemoPersonaKey): void {
  write(switchKey, persona);
}

/** The persona the switcher asked for, if any. */
export function pendingPersona(): string | null {
  return read(switchKey);
}

/** The switch is done, or given up. */
export function clearPendingPersona(): void {
  write(switchKey, null);
}
