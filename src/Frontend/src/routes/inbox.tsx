import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { InboxPage } from "@/features/notifications/center/InboxPage";
import { inboxSearchSchema } from "@/features/notifications/center/inbox-search";

/**
 * `/inbox?unread=true`: the user's in-app notifications (#82), for `notifications.inbox` (every persona). The header's
 * bell shows the newest of them; this page has all, with an unread-only view.
 */
export const Route = createFileRoute("/inbox")({
  staticData: { breadcrumb: "Inbox" },
  validateSearch: inboxSearchSchema,
  beforeLoad: (options) => requireNavAccess("inbox", options),
  component: InboxPage,
});
