import { Link } from "@tanstack/react-router";
import { alertTypeLabels } from "@/features/monitoring/alerts/alert-queue-search";
import { useAlertRow } from "@/features/monitoring/alerts/alert-row-context";
import { AlertStatusLabel } from "@/features/monitoring/alerts/AlertStatusLabel";
import { EscalationStatus } from "@/features/monitoring/alerts/EscalationStatus";
import type { AlertResponse } from "@/shared/api/generated/monitoring";
import { Button } from "@/shared/ui/button";

// The queue's cells (alert-columns.tsx). Each control's name is its visible text, then the alert's title
// ("Acknowledge: High heart rate"), so a screen reader that lists the page's buttons or links can tell them apart, and
// a speech user can say the visible word (WCAG 2.5.3).

/** A row's controls are in the Tab order only while the row has the roving focus. */
function useRowTabIndex(alert: AlertResponse): 0 | -1 {
  return useAlertRow().activeId === alert.id ? 0 : -1;
}

export function SelectCell({ alert }: { alert: AlertResponse }) {
  const { selected, toggle } = useAlertRow();
  return (
    <input
      type="checkbox"
      className="size-4 cursor-pointer accent-primary"
      tabIndex={useRowTabIndex(alert)}
      checked={selected.has(alert.id)}
      aria-label={`Select ${alert.title}`}
      onChange={() => {
        toggle(alert.id);
      }}
    />
  );
}

export function AlertCell({ alert }: { alert: AlertResponse }) {
  const repeats = Number(alert.repeatCount);
  return (
    <div className="flex min-w-48 flex-col gap-0.5 whitespace-normal">
      <span className="font-medium">{alert.title}</span>
      <span className="text-sm text-muted-foreground">{alert.description}</span>
      <span className="text-xs text-muted-foreground">
        {alertTypeLabels[alert.type]}
        {repeats > 0 &&
          ` · repeated ${String(repeats)} ${repeats === 1 ? "time" : "times"}`}
      </span>
    </div>
  );
}

export function StatusCell({ alert }: { alert: AlertResponse }) {
  const { onEscalationDue } = useAlertRow();
  return (
    <div className="flex flex-col items-start gap-1">
      <AlertStatusLabel status={alert.status} />
      <EscalationStatus alert={alert} onDue={onEscalationDue} />
    </div>
  );
}

/** The case of the alert, on the tab where its cause is: the care plan for a missed milestone, else the readings. */
export function CaseCell({ alert }: { alert: AlertResponse }) {
  return (
    <Link
      to="/cases/$caseId"
      params={{ caseId: alert.caseId }}
      search={{
        tab: alert.type === "missedMilestone" ? "care-plan" : "observations",
      }}
      tabIndex={useRowTabIndex(alert)}
      aria-label={`View case: ${alert.title}`}
      className="font-medium whitespace-nowrap text-primary underline-offset-4 hover:underline focus-visible:underline"
    >
      View case
    </Link>
  );
}

export function ActionsCell({ alert }: { alert: AlertResponse }) {
  const { pending, onAcknowledge, onResolve } = useAlertRow();
  const tabIndex = useRowTabIndex(alert);
  const running = pending.has(alert.id);
  return (
    <div className="flex justify-end gap-2">
      {alert.status === "open" && (
        <Button
          type="button"
          size="sm"
          variant="outline"
          tabIndex={tabIndex}
          disabled={running}
          aria-keyshortcuts="a"
          aria-label={`Acknowledge: ${alert.title}`}
          onClick={() => {
            onAcknowledge(alert);
          }}
        >
          Acknowledge
        </Button>
      )}
      {alert.status !== "resolved" && (
        <Button
          type="button"
          size="sm"
          variant="ghost"
          tabIndex={tabIndex}
          disabled={running}
          aria-keyshortcuts="r"
          aria-label={`Resolve: ${alert.title}`}
          onClick={() => {
            onResolve(alert);
          }}
        >
          Resolve
        </Button>
      )}
    </div>
  );
}
