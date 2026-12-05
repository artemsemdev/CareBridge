import type { CurrentUser, Role } from "@/shared/auth/types";
import type { TourStep } from "@/shared/tour/ProductTour";

/**
 * The product tour per role (#100): five to seven steps that point at the shell (`data-tour` on the navigation links,
 * the synthetic-data banner, the command palette button and the user menu) and say what each part is for and what to
 * try there. Every step's element is one the role's shell shows (tour-steps.test.ts checks it against the navigation),
 * so the tour never points at something the user cannot open.
 */

const bannerStep: TourStep = {
  id: "synthetic-data",
  target: "synthetic-banner",
  title: "Synthetic data only",
  body: "Every patient, reading and person in CareBridge is made up, and it is not a medical device. The demo data is reset on a schedule; this bar shows when it last was.",
};

const commandPaletteStep: TourStep = {
  id: "command-palette",
  target: "command-palette",
  title: "Go anywhere from the keyboard",
  body: "Press Ctrl K (⌘K on a Mac) to jump to any screen you have access to by typing its name.",
};

const userMenuStep: TourStep = {
  id: "user-menu",
  target: "user-menu",
  side: "bottom",
  title: "Switch persona, or replay this tour",
  body: "Your menu switches the theme, signs you in as another persona to see the same data from their side, and starts this tour again.",
};

function welcome(name: string, text: string): TourStep {
  return { id: "welcome", title: `Welcome, ${name}`, body: text };
}

const stepsByRole: Record<Role, (user: CurrentUser) => readonly TourStep[]> = {
  CareCoordinator: (user) => [
    welcome(
      user.name,
      "As a care coordinator you look after patients in the weeks after they leave hospital. This tour shows where your work lives; it takes a minute.",
    ),
    {
      id: "cases",
      target: "nav-cases",
      side: "right",
      title: "Cases: your caseload",
      body: "Every patient you coordinate, with their care plan, readings, tasks, appointments and timeline. Start a new intake here; the care plan activates by itself.",
    },
    {
      id: "alerts",
      target: "nav-alerts",
      side: "right",
      title: "Alerts, as they happen",
      body: "Readings outside a patient's thresholds and missed milestones raise alerts, critical ones first. They appear here without a reload.",
    },
    {
      id: "tasks",
      target: "nav-tasks",
      side: "right",
      title: "Tasks: the work queue",
      body: "Every alert becomes a follow-up task with an SLA due date. Start it, complete it, and the case's timeline records it.",
    },
    {
      id: "inbox",
      target: "nav-inbox",
      side: "right",
      title: "Your inbox",
      body: "Notifications meant for you, such as a missed appointment, also under the bell in the header.",
    },
    bannerStep,
    userMenuStep,
  ],
  Clinician: (user) => [
    welcome(
      user.name,
      "As a clinician you review the patients who need one: alerts to triage and care plans to adjust.",
    ),
    {
      id: "alerts",
      target: "nav-alerts",
      side: "right",
      title: "Alerts to triage",
      body: "Acknowledge an alert to tell the team you are on it, then resolve it with a note. Critical ones come first.",
    },
    {
      id: "cases",
      target: "nav-cases",
      side: "right",
      title: "Cases and their vitals",
      body: "Open a case to read its vital-sign charts on the Observations tab and its milestones on the Care plan tab.",
    },
    {
      id: "insights",
      target: "nav-insights",
      side: "right",
      title: "Insights",
      body: "The operations dashboard and each case's timeline: everything that happened to a patient, in order.",
    },
    bannerStep,
    userMenuStep,
  ],
  OpsManager: (user) => [
    welcome(
      user.name,
      "As the operations manager you watch the whole service: workload, SLAs and who works on what.",
    ),
    {
      id: "insights",
      target: "nav-insights",
      side: "right",
      title: "The dashboard",
      body: "Open alerts, task SLAs and workload, kept up to date from every part of the system. It is where you land.",
    },
    {
      id: "tasks",
      target: "nav-tasks",
      side: "right",
      title: "Assign the work",
      body: "The team's work queue: assign unassigned tasks and spot the overdue ones.",
    },
    {
      id: "audit",
      target: "nav-audit",
      side: "right",
      title: "Audit log",
      body: "Who did what, and who opened which case, in a tamper-evident log.",
    },
    commandPaletteStep,
    bannerStep,
    userMenuStep,
  ],
  Auditor: (user) => [
    welcome(
      user.name,
      "As the auditor you check the record without seeing case data: what happened, who did it and whether the log is intact.",
    ),
    {
      id: "audit",
      target: "nav-audit",
      side: "right",
      title: "The audit log",
      body: "Every event and every access to a case, chained by hash. The chain is verified at the top; open a record to read it in full, or export a case's trail as CSV.",
    },
    commandPaletteStep,
    bannerStep,
    userMenuStep,
  ],
};

/** The tour for the user's first role; empty for a user without a role the SPA knows. */
export function tourStepsFor(user: CurrentUser): readonly TourStep[] {
  const role = user.roles[0];
  return role === undefined ? [] : stepsByRole[role](user);
}
