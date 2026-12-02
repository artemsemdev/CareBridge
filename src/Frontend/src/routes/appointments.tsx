import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/appointments`: routed and guarded, not built yet. */
export const Route = createFileRoute("/appointments")({
  staticData: { breadcrumb: "Appointments" },
  beforeLoad: (options) => requireNavAccess("appointments", options),
  component: AppointmentsPage,
});

function AppointmentsPage() {
  return (
    <PlaceholderPage
      title="Appointments"
      description="Follow-up visits, lab work and specialist appointments. They arrive with Coordination & Notifications (M5)."
    />
  );
}
