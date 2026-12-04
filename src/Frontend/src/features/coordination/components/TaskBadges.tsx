import {
  CircleCheckIcon,
  CircleDotIcon,
  CirclePauseIcon,
  CirclePlayIcon,
  CircleSlashIcon,
} from "lucide-react";
import {
  taskPriorityLabels,
  taskStatusLabels,
} from "@/features/coordination/tasks/task-queue-search";
import type {
  CareTaskStatus,
  TaskPriority,
} from "@/shared/api/generated/coordination";
import { Badge } from "@/shared/ui/badge";
import { StatusBadge } from "@/shared/ui/status-badge";
import type { StatusTone } from "@/shared/ui/status-badge";

const priorityTones: Record<TaskPriority, StatusTone> = {
  urgent: "critical",
  high: "high",
  medium: "medium",
  low: "info",
};

/** A task's priority as a badge: a status tone with its own icon and the word, never colour alone. */
export function TaskPriorityBadge({ priority }: { priority: TaskPriority }) {
  return (
    <StatusBadge tone={priorityTones[priority]}>
      {taskPriorityLabels[priority]}
    </StatusBadge>
  );
}

const statusIcons: Record<CareTaskStatus, typeof CircleDotIcon> = {
  open: CircleDotIcon,
  inProgress: CirclePlayIcon,
  deferred: CirclePauseIcon,
  completed: CircleCheckIcon,
  canceled: CircleSlashIcon,
};

/** A task's status as an outline badge with its icon and label ("In progress"). */
export function TaskStatusBadge({ status }: { status: CareTaskStatus }) {
  const Icon = statusIcons[status];
  return (
    <Badge variant="outline">
      <Icon aria-hidden="true" />
      {taskStatusLabels[status]}
    </Badge>
  );
}
