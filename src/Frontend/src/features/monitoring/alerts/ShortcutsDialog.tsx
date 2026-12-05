import { useId } from "react";
import { queueShortcuts } from "@/features/monitoring/alerts/queue-shortcuts";
import {
  setCharacterShortcutsEnabled,
  useCharacterShortcutsEnabled,
} from "@/features/monitoring/alerts/shortcut-preference";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from "@/shared/ui/dialog";
import { Kbd, KbdGroup } from "@/shared/ui/kbd";
import { Label } from "@/shared/ui/label";

interface ShortcutsDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** The user may triage: without it the shortcuts that change alerts are left out. */
  canTriage: boolean;
}

/**
 * The queue's keyboard shortcuts (`?`), from the same table the queue implements (`queue-shortcuts.ts`), as a
 * description list: each key or key combination, then what it does; and the switch that turns the single-character
 * shortcuts off (`shortcut-preference.ts`, WCAG 2.1.4).
 */
export function ShortcutsDialog({
  open,
  onOpenChange,
  canTriage,
}: ShortcutsDialogProps) {
  const shortcuts = queueShortcuts.filter(
    (shortcut) => canTriage || !shortcut.triage,
  );
  const characterShortcuts = useCharacterShortcutsEnabled();
  const checkboxId = useId();
  const hintId = useId();
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Keyboard shortcuts</DialogTitle>
          <DialogDescription>
            {canTriage
              ? "Triage the queue from the keyboard. Shortcuts pause while you type in a field."
              : "Move through the queue from the keyboard. Your role reads alerts but does not triage them."}
          </DialogDescription>
        </DialogHeader>
        <dl className="grid grid-cols-[auto_1fr] items-center gap-x-6 gap-y-2 text-sm">
          {shortcuts.map((shortcut) => (
            <div key={shortcut.id} className="contents">
              <dt>
                <KbdGroup>
                  {shortcut.keys.map((key, index) => (
                    <span key={key} className="inline-flex items-center gap-1">
                      {index > 0 && (
                        <span className="text-muted-foreground">
                          {shortcut.keys[0] === "Shift" ? "+" : "or"}
                        </span>
                      )}
                      <Kbd>{key}</Kbd>
                    </span>
                  ))}
                </KbdGroup>
              </dt>
              <dd>{shortcut.description}</dd>
            </div>
          ))}
        </dl>
        <div className="flex items-start gap-3 border-t pt-4">
          <input
            id={checkboxId}
            type="checkbox"
            className="mt-0.5 size-4 shrink-0 cursor-pointer accent-primary"
            checked={characterShortcuts}
            aria-describedby={hintId}
            onChange={(event) => {
              setCharacterShortcutsEnabled(event.target.checked);
            }}
          />
          <div className="flex flex-col gap-1">
            <Label htmlFor={checkboxId}>Single-key shortcuts</Label>
            <p id={hintId} className="text-sm text-muted-foreground">
              The letter and question mark shortcuts. Turn them off if you use
              speech input; the arrow keys, Home, End, Enter, Space and Escape
              keep working on a row.
            </p>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}
