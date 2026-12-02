import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { PlaceholderPage } from "@/app/routing/PlaceholderPage";

/** `/tasks`: routed and guarded, not built yet. */
export const Route = createFileRoute("/tasks")({
  staticData: { breadcrumb: "Tasks" },
  beforeLoad: (options) => requireNavAccess("tasks", options),
  component: TasksPage,
});

function TasksPage() {
  return (
    <PlaceholderPage
      title="Tasks"
      description="The care team's work queue: outreach and follow-up tasks. It arrives with Coordination & Notifications (M5)."
    />
  );
}
