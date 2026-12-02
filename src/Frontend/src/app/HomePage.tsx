import { LogInIcon } from "lucide-react";
import type { CurrentUser } from "@/shared/auth/types";
import { EmptyState } from "@/shared/states/EmptyState";

/** The home page: a placeholder until the dashboards of the later milestones (M3 onward) replace it. */
export function HomePage({ user }: { user: CurrentUser | null }) {
  if (user === null) {
    return (
      <>
        <h1 className="sr-only">CareBridge</h1>
        <EmptyState
          icon={LogInIcon}
          title="You are not signed in"
          description="Sign in to see your caseload, alerts and tasks. All data in CareBridge is synthetic."
        />
      </>
    );
  }
  return (
    <div className="mx-auto flex w-full max-w-3xl flex-col gap-2">
      <h1 className="text-3xl font-semibold tracking-tight">
        Welcome, {user.name}
      </h1>
      <p className="text-muted-foreground">
        The CareBridge v2 walking skeleton. Your work queue, alerts and tasks
        appear here as the care coordination screens arrive.
      </p>
    </div>
  );
}
