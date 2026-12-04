import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/**
 * `/appointments`: routed and guarded; the schedule across cases is not built yet. Each case's appointments are on its
 * Appointments tab (#82).
 */
export const Route = createFileRoute("/appointments")({
  staticData: { breadcrumb: "Appointments" },
  beforeLoad: (options) => requireNavAccess("appointments", options),
  component: AppointmentsPage,
});

function AppointmentsPage() {
  return (
    <PlaceholderPage
      title="Appointments"
      description="The schedule across every case is not built yet. Propose, book and complete a patient's follow-up visits, lab work and specialist appointments on the Appointments tab of their case."
    />
  );
}
