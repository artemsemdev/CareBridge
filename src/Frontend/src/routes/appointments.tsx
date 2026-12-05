import { createFileRoute, Link } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";
import { Button } from "@/shared/ui/button";

/**
 * `/appointments`: routed and guarded, with no list of its own. Each case's appointments are on its Appointments tab
 * (#82), which the page points to.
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
      summary="Appointments are on each case's Appointments tab"
      description="Propose, book and complete a patient's follow-up visits, lab work and specialist appointments on the Appointments tab of their case. This screen does not list them across cases."
      action={
        <Button variant="outline" asChild>
          <Link to="/cases">Go to cases</Link>
        </Button>
      }
    />
  );
}
