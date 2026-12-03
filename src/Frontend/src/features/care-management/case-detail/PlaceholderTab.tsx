import { HourglassIcon } from "lucide-react";
import type { PlaceholderCaseTab } from "@/features/care-management/case-detail/case-detail-search";
import { EmptyState } from "@/shared/states/EmptyState";

/** What each placeholder says: the context its data arrives with. */
const titles: Record<PlaceholderCaseTab, string> = {
  observations: "Observations arrive with Monitoring",
  alerts: "Alerts arrive with Monitoring",
  tasks: "Tasks arrive with Coordination",
  appointments: "Appointments arrive with Coordination",
  timeline: "The timeline arrives with Insights",
  audit: "The audit trail arrives with Audit",
};

/** A case tab whose context is still to come: says so, and which context brings it. */
export function PlaceholderTab({ tab }: { tab: PlaceholderCaseTab }) {
  return (
    <EmptyState
      icon={HourglassIcon}
      title={titles[tab]}
      description="This part of the case is not built yet: it fills in when its bounded context is rewritten."
    />
  );
}
