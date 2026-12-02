import { useEffect } from "react";
import { groupNavigation } from "@/shared/layout/navigation";
import type { NavItem } from "@/shared/layout/navigation";
import {
  Command,
  CommandDialog,
  CommandEmpty,
  CommandGroup,
  CommandInput,
  CommandItem,
  CommandList,
} from "@/shared/ui/command";

interface CommandPaletteProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** The screens to offer: the navigation the user may see. */
  items: readonly NavItem[];
  onNavigate: (href: string) => void;
}

/** True for the palette's shortcut: ⌘K on macOS, Ctrl+K elsewhere. */
function isPaletteShortcut(event: KeyboardEvent): boolean {
  return event.key.toLowerCase() === "k" && (event.metaKey || event.ctrlKey);
}

/**
 * The command palette (⌘K / Ctrl+K): type to find a screen and open it. It lists the navigation items the user may
 * see; later milestones add actions and search results as further groups.
 */
export function CommandPalette({
  open,
  onOpenChange,
  items,
  onNavigate,
}: CommandPaletteProps) {
  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if (isPaletteShortcut(event)) {
        event.preventDefault();
        onOpenChange(!open);
      }
    }
    window.addEventListener("keydown", onKeyDown);
    return () => {
      window.removeEventListener("keydown", onKeyDown);
    };
  }, [open, onOpenChange]);

  return (
    <CommandDialog
      open={open}
      onOpenChange={onOpenChange}
      title="Command palette"
      description="Search for a screen to open."
    >
      {/* cmdk names its input with aria-labelledby, pointing at a visually hidden label it renders from `label`. */}
      <Command label="Go to">
        <CommandInput placeholder="Go to…" />
        <CommandList>
          <CommandEmpty>No matching screens.</CommandEmpty>
          {groupNavigation(items).map(({ group, label, items: groupItems }) => (
            <CommandGroup key={group} heading={label}>
              {groupItems.map((item) => (
                <CommandItem
                  key={item.id}
                  value={item.label}
                  keywords={
                    item.keywords === undefined ? [] : [...item.keywords]
                  }
                  onSelect={() => {
                    onOpenChange(false);
                    onNavigate(item.href);
                  }}
                >
                  <item.icon aria-hidden="true" />
                  {item.label}
                </CommandItem>
              ))}
            </CommandGroup>
          ))}
        </CommandList>
      </Command>
    </CommandDialog>
  );
}
