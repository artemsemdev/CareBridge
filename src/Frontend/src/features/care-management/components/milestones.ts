import type {
  MilestoneKind,
  MilestoneStatus,
} from "@/shared/api/generated/care-management";

/** What the API tells about a milestone that the screens need: the plan's and the case's summary both have it. */
interface MilestoneLike {
  dueDate: string;
  status: MilestoneStatus;
}

/**
 * Where a milestone stands for the user. It is the API's status, with `due` split in two: a due milestone whose due
 * date has passed is **overdue** (the scheduler marks it missed after a grace period, src/Contexts/CareManagement/
 * README.md, "Milestone scheduler"). A pending milestone is **upcoming**.
 */
export type MilestoneState =
  "upcoming" | "due" | "overdue" | "completed" | "skipped" | "missed";

export const milestoneStateLabels: Record<MilestoneState, string> = {
  upcoming: "Upcoming",
  due: "Due",
  overdue: "Overdue",
  completed: "Completed",
  skipped: "Skipped",
  missed: "Missed",
};

export const milestoneKindLabels: Record<MilestoneKind, string> = {
  phoneCall: "Phone call",
  appointment: "Appointment",
  medicationReview: "Medication review",
  education: "Education",
  selfMonitoring: "Self-monitoring",
  other: "Other",
};

/** The state of a milestone on `today` (`yyyy-MM-dd`, UTC). */
export function milestoneState(
  milestone: MilestoneLike,
  today: string,
): MilestoneState {
  switch (milestone.status) {
    case "pending":
      return "upcoming";
    case "due":
      return milestone.dueDate < today ? "overdue" : "due";
    default:
      return milestone.status;
  }
}

/** A pending or due milestone: one that can still be completed or skipped. */
export function isOpen(milestone: MilestoneLike): boolean {
  return milestone.status === "pending" || milestone.status === "due";
}

/** The milestones by due date, earliest first; milestones due the same day keep the template's order. */
export function byDueDate<Milestone extends MilestoneLike>(
  milestones: readonly Milestone[],
): Milestone[] {
  return milestones.toSorted((a, b) => a.dueDate.localeCompare(b.dueDate));
}

/** The open milestone that falls due first, if any. */
export function nextOpenMilestone<Milestone extends MilestoneLike>(
  milestones: readonly Milestone[],
): Milestone | undefined {
  return byDueDate(milestones).find(isOpen);
}

/** How many milestones a plan has in each status, and how many are resolved (completed, skipped or missed). */
export interface MilestoneCounts {
  total: number;
  resolved: number;
  completed: number;
  skipped: number;
  missed: number;
  due: number;
  pending: number;
}

export function countMilestones(
  milestones: readonly MilestoneLike[],
): MilestoneCounts {
  const count = (status: MilestoneStatus) =>
    milestones.filter((milestone) => milestone.status === status).length;
  const completed = count("completed");
  const skipped = count("skipped");
  const missed = count("missed");
  return {
    total: milestones.length,
    resolved: completed + skipped + missed,
    completed,
    skipped,
    missed,
    due: count("due"),
    pending: count("pending"),
  };
}
