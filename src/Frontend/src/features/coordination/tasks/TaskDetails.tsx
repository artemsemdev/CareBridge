import { Link } from "@tanstack/react-router";
import { UserPlusIcon } from "lucide-react";
import type { ReactNode } from "react";
import type { TaskAction } from "@/features/coordination/api/tasks";
import {
  TaskPriorityBadge,
  TaskStatusBadge,
} from "@/features/coordination/components/TaskBadges";
import { TaskDue } from "@/features/coordination/components/TaskDue";
import { formatUtcTime } from "@/features/coordination/components/format";
import {
  assigneeLabel,
  blockedTaskAction,
  isClosedTask,
  taskActionOrder,
} from "@/features/coordination/tasks/task-actions";
import type { TaskAbilities } from "@/features/coordination/tasks/task-actions";
import { taskHistory } from "@/features/coordination/tasks/task-history";
import { TaskActionButtons } from "@/features/coordination/tasks/TaskActionButtons";
import type { TaskResponse } from "@/shared/api/generated/coordination";
import { Button } from "@/shared/ui/button";

export interface TaskDetailsProps {
  task: TaskResponse;
  abilities: TaskAbilities;
  running?: boolean;
  /** The outcome of the last failed change (`TaskNoticeAlert`), shown above the actions. */
  notice?: ReactNode;
  onAction: (task: TaskResponse, action: TaskAction) => void;
  onAssignToMe: (task: TaskResponse) => void;
  /** Opens the "Assign to someone else" dialog (`coordination.assign`). */
  onAssignOther: (task: TaskResponse) => void;
}

const linkClass =
  "font-medium text-primary underline-offset-4 hover:underline focus-visible:underline";

/**
 * The body of the task drawer: status, priority and SLA; the changes the user may make, and why an action the status
 * allows is refused to them (an assignment rule); what to do; who has it; where it comes from (the case, the alert on
 * the alert queue, the milestone on the case's care plan); and its history.
 */
export function TaskDetails({
  task,
  abilities,
  running = false,
  notice,
  onAction,
  onAssignToMe,
  onAssignOther,
}: TaskDetailsProps) {
  const blocked = abilities.canWrite
    ? taskActionOrder.flatMap((action) => {
        const reason = blockedTaskAction(task, action, abilities.subject);
        return reason === undefined ? [] : [reason];
      })
    : [];
  return (
    <div className="flex flex-col gap-5">
      <div className="flex flex-wrap items-center gap-2">
        <TaskStatusBadge status={task.status} />
        <TaskPriorityBadge priority={task.priority} />
        <TaskDue task={task} />
      </div>

      {notice}

      <section aria-label="Actions" className="flex flex-col gap-2">
        <TaskActionButtons
          task={task}
          abilities={abilities}
          running={running}
          onAction={onAction}
          onAssignToMe={onAssignToMe}
        />
        {abilities.canAssign && !isClosedTask(task) && (
          <Button
            type="button"
            size="sm"
            variant="ghost"
            className="self-start"
            disabled={running}
            onClick={() => {
              onAssignOther(task);
            }}
          >
            <UserPlusIcon aria-hidden="true" />
            Assign to someone else
          </Button>
        )}
        {blocked.map((reason) => (
          <p key={reason} className="text-sm text-muted-foreground">
            {reason}
          </p>
        ))}
        {!abilities.canWrite && !abilities.canAssign && (
          <p className="text-sm text-muted-foreground">
            Your role can read tasks but not change them.
          </p>
        )}
      </section>

      {task.description.trim() !== "" && (
        <section
          aria-labelledby="task-description"
          className="flex flex-col gap-1"
        >
          <h3 id="task-description" className="text-sm font-semibold">
            What to do
          </h3>
          <p className="text-sm whitespace-pre-line">{task.description}</p>
        </section>
      )}

      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
        <dt className="text-muted-foreground">Assignee</dt>
        <dd>{assigneeLabel(task.assigneeId, abilities.subject)}</dd>
        <dt className="text-muted-foreground">Case</dt>
        <dd>
          <Link
            to="/cases/$caseId"
            params={{ caseId: task.caseId }}
            className={linkClass}
          >
            Open the case
          </Link>
        </dd>
        {task.alertId !== null && (
          <>
            <dt className="text-muted-foreground">Alert</dt>
            <dd>
              <Link
                to="/alerts"
                search={{
                  caseId: task.caseId,
                  status: "open,acknowledged,resolved",
                }}
                className={linkClass}
              >
                View the alert in the alert queue
              </Link>
            </dd>
          </>
        )}
        {task.milestoneId !== null && (
          <>
            <dt className="text-muted-foreground">Milestone</dt>
            <dd>
              <Link
                to="/cases/$caseId"
                params={{ caseId: task.caseId }}
                search={{ tab: "care-plan" }}
                className={linkClass}
              >
                View the milestone on the care plan
              </Link>
            </dd>
          </>
        )}
      </dl>

      <section aria-labelledby="task-history" className="flex flex-col gap-2">
        <h3 id="task-history" className="text-sm font-semibold">
          History
        </h3>
        <ol className="flex flex-col gap-1 text-sm">
          {taskHistory(task, abilities.subject).map((entry) => (
            <li key={entry.key} className="flex flex-wrap gap-x-2">
              <span>{entry.text}</span>
              <time dateTime={entry.at} className="text-muted-foreground">
                {formatUtcTime(entry.at)}
              </time>
            </li>
          ))}
        </ol>
      </section>
    </div>
  );
}
