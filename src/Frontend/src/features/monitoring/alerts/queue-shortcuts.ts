/**
 * The alert queue's keyboard shortcuts (#75): one table that the shortcuts dialog shows and `useQueueShortcuts`
 * implements, so the help can never drift from the behaviour.
 *
 * Where they work:
 * - `page`: anywhere on the queue page, except while typing (a text field, a select, a text area) or in a dialog or menu.
 * - `row`: while an alert row (or a control in it) has the focus. `j` and `k` also work from elsewhere on the page:
 *   they move the focus into the queue first.
 *
 * Shortcuts that change alerts (`triage`) need `alerts.triage`; for a read-only role they do nothing and the dialog
 * leaves them out. Letters are lower-case; Shift+A is the capital.
 */
export interface QueueShortcut {
  id: QueueShortcutId;
  /** The keys, as the dialog shows them. */
  keys: readonly string[];
  description: string;
  scope: "page" | "row";
  triage: boolean;
}

export type QueueShortcutId =
  | "next"
  | "previous"
  | "first"
  | "last"
  | "open"
  | "select"
  | "acknowledge"
  | "resolve"
  | "acknowledgeSelected"
  | "clearSelection"
  | "help";

export const queueShortcuts: readonly QueueShortcut[] = [
  {
    id: "next",
    keys: ["j", "↓"],
    description: "Next alert",
    scope: "row",
    triage: false,
  },
  {
    id: "previous",
    keys: ["k", "↑"],
    description: "Previous alert",
    scope: "row",
    triage: false,
  },
  {
    id: "first",
    keys: ["Home"],
    description: "First alert",
    scope: "row",
    triage: false,
  },
  {
    id: "last",
    keys: ["End"],
    description: "Last alert",
    scope: "row",
    triage: false,
  },
  {
    id: "open",
    keys: ["Enter"],
    description: "Open the alert's case",
    scope: "row",
    triage: false,
  },
  {
    id: "select",
    keys: ["x", "Space"],
    description: "Select or deselect the alert",
    scope: "row",
    triage: true,
  },
  {
    id: "acknowledge",
    keys: ["a"],
    description: "Acknowledge the alert",
    scope: "row",
    triage: true,
  },
  {
    id: "resolve",
    keys: ["r"],
    description: "Resolve the alert, with a note",
    scope: "row",
    triage: true,
  },
  {
    id: "acknowledgeSelected",
    keys: ["Shift", "A"],
    description: "Acknowledge the selected alerts",
    scope: "page",
    triage: true,
  },
  {
    id: "clearSelection",
    keys: ["Esc"],
    description: "Clear the selection",
    scope: "row",
    triage: true,
  },
  {
    id: "help",
    keys: ["?"],
    description: "Show the keyboard shortcuts",
    scope: "page",
    triage: false,
  },
];

/** The shortcut a key press asks for, or `undefined`. `onRow`: the focus is on a row itself, not a control in it. */
export function shortcutFor(
  event: Pick<KeyboardEvent, "key" | "shiftKey">,
  onRow: boolean,
): QueueShortcutId | undefined {
  switch (event.key) {
    case "j":
    case "ArrowDown":
      return "next";
    case "k":
    case "ArrowUp":
      return "previous";
    case "Home":
      return "first";
    case "End":
      return "last";
    case "Enter":
      return onRow ? "open" : undefined;
    case " ":
      return onRow ? "select" : undefined;
    case "x":
      return "select";
    case "a":
      return "acknowledge";
    case "A":
      return event.shiftKey ? "acknowledgeSelected" : undefined;
    case "r":
      return "resolve";
    case "Escape":
      return "clearSelection";
    case "?":
      return "help";
    default:
      return undefined;
  }
}

const textInputTypes = new Set([
  "text",
  "search",
  "email",
  "number",
  "password",
  "tel",
  "url",
  "date",
  "datetime-local",
  "month",
  "time",
  "week",
]);

/**
 * True when a key press belongs to something else: typing in a field (a text input, a text area, a select, an
 * editable element) or a dialog, menu or listbox, which have their own keys.
 */
export function isOwnedElsewhere(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) {
    return false;
  }
  if (target instanceof HTMLInputElement) {
    return textInputTypes.has(target.type);
  }
  if (
    target instanceof HTMLTextAreaElement ||
    target instanceof HTMLSelectElement ||
    (target instanceof HTMLElement && target.isContentEditable)
  ) {
    return true;
  }
  return (
    target.closest(
      '[role="dialog"], [role="alertdialog"], [role="menu"], [role="listbox"]',
    ) !== null
  );
}
