import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/audit`: routed and guarded, not built yet. */
export const Route = createFileRoute("/audit")({
  staticData: { breadcrumb: "Audit log" },
  beforeLoad: (options) => requireNavAccess("audit", options),
  component: AuditLogPage,
});

function AuditLogPage() {
  return (
    <PlaceholderPage
      title="Audit log"
      description="The tamper-evident audit log, its hash-chain verification and export. It arrives with Audit & Insights (M6)."
    />
  );
}
