import type { MouseEvent } from "react";

/**
 * The click handler of the shell's links (sidebar, breadcrumbs): a plain left click goes through `onNavigate` (the
 * router, #54) instead of loading the page again. The links stay real `<a href>` elements, so a click with a modifier
 * key (new tab, new window, download) or a middle click keeps the browser's own behavior, and without `onNavigate`
 * (Storybook) they are ordinary links.
 */
export function linkClickHandler(
  onNavigate: ((href: string) => void) | undefined,
) {
  return (event: MouseEvent<HTMLAnchorElement>) => {
    if (
      onNavigate === undefined ||
      event.defaultPrevented ||
      event.button !== 0 ||
      event.metaKey ||
      event.ctrlKey ||
      event.shiftKey ||
      event.altKey
    ) {
      return;
    }
    const href = event.currentTarget.getAttribute("href");
    if (href === null) {
      return;
    }
    event.preventDefault();
    onNavigate(href);
  };
}
