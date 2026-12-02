import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/admin`: routed and guarded, not built yet. */
export const Route = createFileRoute("/admin")({
  staticData: { breadcrumb: "Configuration" },
  beforeLoad: (options) => requireNavAccess("admin", options),
  component: ConfigurationPage,
});

function ConfigurationPage() {
  return (
    <PlaceholderPage
      title="Configuration"
      description="Notification templates, alert thresholds and the demo data reset. They arrive with the monitoring (M4), notifications (M5) and launch (M8) milestones."
    />
  );
}
