import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/alerts`: routed and guarded, not built yet. */
export const Route = createFileRoute("/alerts")({
  staticData: { breadcrumb: "Alerts" },
  beforeLoad: (options) => requireNavAccess("alerts", options),
  component: AlertsPage,
});

function AlertsPage() {
  return (
    <PlaceholderPage
      title="Alerts"
      description="Alerts raised by the monitoring rules, to acknowledge, escalate and resolve. They arrive with Monitoring & Care Gaps (M4)."
    />
  );
}
