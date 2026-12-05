import { useRef } from "react";

type AutoFocusHandler = ((event: Event) => void) | undefined;

/**
 * CareBridge: gives the focus back to what had it when a dialog or sheet opened (WCAG 2.4.3, focus order). Radix UI
 * returns it to the dialog's `DialogTrigger`; a dialog opened another way (a button that sets `open`, a keyboard
 * shortcut, a menu item) has none, and the focus fell to the page's body on close, so a keyboard or screen reader
 * user had to find their place again. A caller's own handler runs first; when it calls `preventDefault()` (it moves
 * the focus itself, as the alert queue does), nothing else happens. When the element is gone (a menu item, a row that
 * left the list), Radix UI's default applies.
 */
export function useReturnFocus(
  onOpenAutoFocus: AutoFocusHandler,
  onCloseAutoFocus: AutoFocusHandler,
) {
  const returnFocus = useRef<HTMLElement | null>(null);
  return {
    // Radix UI calls it before it moves the focus into the dialog.
    onOpenAutoFocus: (event: Event) => {
      const active = document.activeElement;
      returnFocus.current =
        active instanceof HTMLElement && active !== document.body
          ? active
          : null;
      onOpenAutoFocus?.(event);
    },
    onCloseAutoFocus: (event: Event) => {
      onCloseAutoFocus?.(event);
      const target = returnFocus.current;
      returnFocus.current = null;
      if (!event.defaultPrevented && target?.isConnected === true) {
        event.preventDefault();
        target.focus();
      }
    },
  };
}
