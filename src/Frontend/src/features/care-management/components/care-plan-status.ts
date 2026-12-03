import type { CarePlanStatus } from "@/shared/api/generated/care-management";

export const carePlanStatusLabels: Record<CarePlanStatus, string> = {
  draft: "Draft",
  active: "Active",
  completed: "Completed",
  canceled: "Canceled",
};
