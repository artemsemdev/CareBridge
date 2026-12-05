import { Link } from "@tanstack/react-router";
import { LogInIcon } from "lucide-react";
import type { CurrentUser } from "@/shared/auth/types";
import { visibleNavigation } from "@/shared/layout/navigation";
import type { NavItemId } from "@/shared/layout/navigation";
import { EmptyState } from "@/shared/states/EmptyState";

interface Destination {
  /** The link's text: what the user does there. It is not the navigation's label, so the two links stay distinct. */
  action: string;
  description: string;
}

/**
 * The screens Home points to, in this order, each shown only to a user who may open it (the navigation's permission).
 * Home itself and the screens with no content of their own (Appointments, Configuration) are left out.
 */
const destinations: readonly [NavItemId, Destination][] = [
  [
    "cases",
    {
      action: "Open your caseload",
      description:
        "Each patient's care plan, readings, tasks, appointments and timeline. A new intake starts here.",
    },
  ],
  [
    "alerts",
    {
      action: "Triage alerts",
      description:
        "Readings outside a patient's thresholds and missed milestones, critical first, as they happen.",
    },
  ],
  [
    "tasks",
    {
      action: "Work the task queue",
      description:
        "Follow-up tasks with SLA due dates, on a board by status or as a list.",
    },
  ],
  [
    "insights",
    {
      action: "See the dashboard",
      description:
        "Open alerts, task SLAs and workload across the service, and each case's timeline.",
    },
  ],
  [
    "audit",
    {
      action: "Check the audit log",
      description:
        "Who did what and who opened which case, in a hash-chained log you can verify and export.",
    },
  ],
  [
    "inbox",
    {
      action: "Read your notifications",
      description: "Messages meant for you, such as a missed appointment.",
    },
  ],
];

/**
 * The home page. Signed in: a welcome and links to the screens the user's role works in (Cora's caseload, alerts and
 * tasks; Dr. Lee's alerts and cases; Ava's audit log). Omar lands on the dashboard instead (`landingByRole`). Signed out:
 * a Sign in prompt.
 */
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
  const visible = visibleNavigation(user);
  const shown = destinations.flatMap(([id, destination]) => {
    const item = visible.find((candidate) => candidate.id === id);
    return item === undefined ? [] : [{ item, ...destination }];
  });
  return (
    <div className="mx-auto flex w-full max-w-3xl flex-col gap-6">
      <div className="flex flex-col gap-2">
        <h1 className="text-3xl font-semibold tracking-tight">
          Welcome, {user.name}
        </h1>
        <p className="text-muted-foreground">
          CareBridge coordinates patients&apos; care in the weeks after they
          leave hospital: readings and missed milestones raise alerts, alerts
          become follow-up tasks, and every change is audited. Every patient and
          reading here is synthetic.
        </p>
      </div>
      {shown.length > 0 && (
        <section
          aria-labelledby="home-destinations"
          className="flex flex-col gap-3"
        >
          <h2 id="home-destinations" className="text-lg font-semibold">
            Where to start
          </h2>
          <ul className="grid gap-3 sm:grid-cols-2">
            {shown.map(({ item, action, description }) => {
              const Icon = item.icon;
              return (
                <li
                  key={item.id}
                  className="flex gap-3 rounded-lg border bg-card p-4 text-card-foreground"
                >
                  <Icon
                    aria-hidden="true"
                    className="mt-0.5 size-5 shrink-0 text-muted-foreground"
                  />
                  <div className="flex flex-col gap-1">
                    <Link
                      to={item.href}
                      className="font-medium underline-offset-4 outline-none hover:underline focus-visible:rounded-sm focus-visible:ring-2 focus-visible:ring-ring"
                    >
                      {action}
                    </Link>
                    <p className="text-sm text-muted-foreground">
                      {description}
                    </p>
                  </div>
                </li>
              );
            })}
          </ul>
        </section>
      )}
    </div>
  );
}
