import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/insights`: routed and guarded, not built yet. */
export const Route = createFileRoute("/insights")({
  staticData: { breadcrumb: "Insights" },
  beforeLoad: (options) => requireNavAccess("insights", options),
  component: InsightsPage,
});

function InsightsPage() {
  return (
    <PlaceholderPage
      title="Insights"
      description="The caseload dashboard, SLAs and timelines. It arrives with Audit & Insights (M6)."
    />
  );
}
