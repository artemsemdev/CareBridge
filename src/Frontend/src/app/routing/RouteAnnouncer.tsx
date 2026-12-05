import { useEffect, useState } from "react";

interface RouteAnnouncerProps {
  /** The page's title (`pageTitle`): "Alerts · CareBridge". */
  title: string;
}

/**
 * Keeps `document.title` on the page shown (WCAG 2.4.2) and announces a client-side navigation to screen readers: a
 * router navigation loads no page, so without it a screen reader says nothing when a sidebar link opens another
 * screen. The announcement is the new title, in a polite live region; the first page is not announced (the screen
 * reader reads the loaded page), and neither is a change of filters or tabs, which keeps the title.
 */
export function RouteAnnouncer({ title }: RouteAnnouncerProps) {
  const [shownTitle, setShownTitle] = useState(title);
  const [announcement, setAnnouncement] = useState("");
  if (title !== shownTitle) {
    setShownTitle(title);
    setAnnouncement(title);
  }

  useEffect(() => {
    document.title = title;
  }, [title]);

  return (
    <p
      aria-live="polite"
      aria-atomic="true"
      data-slot="route-announcer"
      className="sr-only"
    >
      {announcement}
    </p>
  );
}
