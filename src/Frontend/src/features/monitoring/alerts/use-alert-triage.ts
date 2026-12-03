import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { toast } from "sonner";
import { summarizeBatch } from "@/features/monitoring/alerts/batch-outcome";
import type { BatchSummary } from "@/features/monitoring/alerts/batch-outcome";
import {
  acknowledgeAlertMutationOptions,
  batchAcknowledgeMutationOptions,
  isStaleAlertError,
  maxBatchSize,
  resolveAlertMutationOptions,
} from "@/features/monitoring/api/alerts";
import { isApiError } from "@/shared/api";
import type { ProblemDetails } from "@/shared/api";
import type { AlertResponse } from "@/shared/api/generated/monitoring";
import { toProblemDetails } from "@/shared/states/problem";

export type TriageAction = "acknowledge" | "resolve";

/**
 * What the last triage action leaves on the queue: the outcomes of a batch acknowledge; `stale` when the alert changed
 * since the queue was read (`412`), `handled` when its status no longer allows the action (`409`, someone acknowledged
 * or resolved it), both after the queue has been read again; or the API's problem.
 */
export type TriageNotice =
  | { kind: "batch"; summary: BatchSummary }
  | { kind: "stale"; action: TriageAction; title: string }
  | { kind: "handled"; action: TriageAction; title: string; detail: string }
  | { kind: "problem"; problem: ProblemDetails };

/**
 * The triage actions of the queue (`alerts.triage`), each over the version of the alert the user saw (its `etag`, in
 * `If-Match` or the batch item). Success is a toast; whatever happens the queue and the counters are read again
 * (`api/alerts.ts`). A failure becomes a notice for the page instead of a thrown error, so the queue stays usable; the
 * actions never reject. `pending` holds the alerts with an action running, whose buttons are disabled.
 */
export function useAlertTriage() {
  const queryClient = useQueryClient();
  const acknowledge = useMutation(acknowledgeAlertMutationOptions(queryClient));
  const resolve = useMutation(resolveAlertMutationOptions(queryClient));
  const batch = useMutation(batchAcknowledgeMutationOptions(queryClient));
  const [notice, setNotice] = useState<TriageNotice>();
  const [pending, setPending] = useState<ReadonlySet<string>>(new Set());

  function track(alerts: readonly AlertResponse[], running: boolean) {
    setPending((previous) => {
      const next = new Set(previous);
      for (const alert of alerts) {
        if (running) {
          next.add(alert.id);
        } else {
          next.delete(alert.id);
        }
      }
      return next;
    });
  }

  function failed(error: unknown, action: TriageAction, alert: AlertResponse) {
    if (isStaleAlertError(error)) {
      setNotice({ kind: "stale", action, title: alert.title });
    } else if (isApiError(error) && error.status === 409) {
      setNotice({
        kind: "handled",
        action,
        title: alert.title,
        detail: error.detail ?? "",
      });
    } else {
      setNotice({ kind: "problem", problem: toProblemDetails(error) });
    }
  }

  async function run(
    alert: AlertResponse,
    action: TriageAction,
    change: () => Promise<unknown>,
  ): Promise<boolean> {
    setNotice(undefined);
    track([alert], true);
    try {
      await change();
      toast.success(
        action === "acknowledge" ? "Alert acknowledged" : "Alert resolved",
        { description: alert.title },
      );
      return true;
    } catch (error) {
      failed(error, action, alert);
      return false;
    } finally {
      track([alert], false);
    }
  }

  return {
    notice,
    pending,
    dismissNotice: () => {
      setNotice(undefined);
    },
    /** Acknowledges one open alert. */
    acknowledge: (alert: AlertResponse) =>
      run(alert, "acknowledge", () =>
        acknowledge.mutateAsync({ id: alert.id, etag: alert.etag }),
      ),
    /** Resolves one alert with a note; `true` when it was resolved. */
    resolve: (alert: AlertResponse, note: string) =>
      run(alert, "resolve", () =>
        resolve.mutateAsync({ id: alert.id, etag: alert.etag, note }),
      ),
    /** Acknowledges the open ones of `alerts` in one batch (at most 100) and reports each outcome. */
    acknowledgeMany: async (alerts: readonly AlertResponse[]) => {
      const open = alerts
        .filter((alert) => alert.status === "open")
        .slice(0, maxBatchSize);
      if (open.length === 0) {
        toast.info("No open alert is selected", {
          description: "Select open alerts with x or their checkboxes first.",
        });
        return;
      }
      setNotice(undefined);
      track(open, true);
      try {
        const results = await batch.mutateAsync(
          open.map((alert) => ({ id: alert.id, etag: alert.etag })),
        );
        setNotice({ kind: "batch", summary: summarizeBatch(results, open) });
      } catch (error) {
        setNotice({ kind: "problem", problem: toProblemDetails(error) });
      } finally {
        track(open, false);
      }
    },
  };
}
