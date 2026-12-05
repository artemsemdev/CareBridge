import { useEffect, useRef } from "react";
import {
  isOwnedElsewhere,
  shortcutFor,
} from "@/features/monitoring/alerts/queue-shortcuts";
import type { QueueShortcutId } from "@/features/monitoring/alerts/queue-shortcuts";
import {
  characterShortcutsEnabled,
  isCharacterKey,
} from "@/features/monitoring/alerts/shortcut-preference";

/** Where a shortcut was pressed. */
export interface ShortcutContext {
  /** The alert row that holds the focus (the row itself or a control in it), or `null` outside the rows. */
  row: HTMLElement | null;
  /** The key that was pressed (`event.key`). */
  key: string;
}

/**
 * Listens for the queue's shortcuts on the whole document while the queue is shown (`queue-shortcuts.ts`), and hands
 * each one to `handle`, which returns `true` when it acted (the key's default is then prevented). Keys pressed with
 * Ctrl, ⌘ or Alt, while typing in a field, or in a dialog or menu never reach it, and neither do the single-character
 * ones while the user has turned them off (`shortcut-preference.ts`, WCAG 2.1.4).
 */
export function useQueueShortcuts(
  handle: (shortcut: QueueShortcutId, context: ShortcutContext) => boolean,
): void {
  const handler = useRef(handle);
  useEffect(() => {
    handler.current = handle;
  });
  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (
        event.defaultPrevented ||
        event.ctrlKey ||
        event.metaKey ||
        event.altKey ||
        isOwnedElsewhere(event.target) ||
        (isCharacterKey(event.key) && !characterShortcutsEnabled())
      ) {
        return;
      }
      const target = event.target instanceof HTMLElement ? event.target : null;
      const row = target?.closest<HTMLElement>("tr[data-alert-id]") ?? null;
      const shortcut = shortcutFor(event, row !== null && row === target);
      if (
        shortcut !== undefined &&
        handler.current(shortcut, { row, key: event.key })
      ) {
        event.preventDefault();
      }
    }
    document.addEventListener("keydown", onKeyDown);
    return () => {
      document.removeEventListener("keydown", onKeyDown);
    };
  }, []);
}
