import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/admin`: routed and guarded, with no settings of its own. */
export const Route = createFileRoute("/admin")({
  staticData: { breadcrumb: "Configuration" },
  beforeLoad: (options) => requireNavAccess("admin", options),
  component: ConfigurationPage,
});

function ConfigurationPage() {
  return (
    <PlaceholderPage
      title="Configuration"
      summary="Nothing to configure here"
      description="Notification templates and alert thresholds cannot be changed from this screen."
    />
  );
}
