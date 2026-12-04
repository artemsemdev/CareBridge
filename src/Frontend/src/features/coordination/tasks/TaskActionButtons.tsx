import { UserCheckIcon } from "lucide-react";
import type { TaskAction } from "@/features/coordination/api/tasks";
import {
  availableTaskActions,
  canAssignToMe,
  taskActionLabels,
} from "@/features/coordination/tasks/task-actions";
import type { TaskAbilities } from "@/features/coordination/tasks/task-actions";
import type { TaskResponse } from "@/shared/api/generated/coordination";
import { Button } from "@/shared/ui/button";

export interface TaskActionButtonsProps {
  task: TaskResponse;
  abilities: TaskAbilities;
  /** The actions to offer, of those available; default: all. */
  only?: readonly TaskAction[];
  /** A change of this task is running: the buttons are disabled. */
  running?: boolean;
  onAction: (task: TaskResponse, action: TaskAction) => void;
  onAssignToMe: (task: TaskResponse) => void;
}

/**
 * The buttons of the changes the user may make to a task now (`task-actions.ts`): the lifecycle actions its status and
 * the assignment rules allow, and "Assign to me" with `coordination.assign`. Each button's name is its visible word,
 * then the task's title ("Start: Review High threshold alert"), so a list of tasks has distinct names (WCAG 2.5.3).
 */
export function TaskActionButtons({
  task,
  abilities,
  only,
  running = false,
  onAction,
  onAssignToMe,
}: TaskActionButtonsProps) {
  const actions = availableTaskActions(task, abilities).filter(
    (action) => only === undefined || only.includes(action),
  );
  const assign = canAssignToMe(task, abilities);
  if (actions.length === 0 && !assign) {
    return null;
  }
  return (
    <div className="flex flex-wrap gap-2">
      {actions.map((action, index) => (
        <Button
          key={action}
          type="button"
          size="sm"
          variant={index === 0 ? "default" : "outline"}
          disabled={running}
          aria-label={`${taskActionLabels[action]}: ${task.title}`}
          onClick={() => {
            onAction(task, action);
          }}
        >
          {taskActionLabels[action]}
        </Button>
      ))}
      {assign && (
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={running}
          aria-label={`Assign to me: ${task.title}`}
          onClick={() => {
            onAssignToMe(task);
          }}
        >
          <UserCheckIcon aria-hidden="true" />
          Assign to me
        </Button>
      )}
    </div>
  );
}
