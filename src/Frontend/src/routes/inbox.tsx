import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/inbox`: routed and guarded, not built yet. */
export const Route = createFileRoute("/inbox")({
  staticData: { breadcrumb: "Inbox" },
  beforeLoad: (options) => requireNavAccess("inbox", options),
  component: InboxPage,
});

function InboxPage() {
  return (
    <PlaceholderPage
      title="Inbox"
      description="Your in-app notifications: alerts, task assignments and reminders. It arrives with Coordination & Notifications (M5)."
    />
  );
}
