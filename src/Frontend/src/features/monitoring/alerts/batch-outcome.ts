import type {
  AlertResponse,
  BatchAcknowledgeAlertResult,
  BatchAcknowledgeOutcome,
} from "@/shared/api/generated/monitoring";

/** How each per-item outcome of a batch acknowledge reads, counted ("3 acknowledged") and for one alert. */
export const batchOutcomeLabels: Record<BatchAcknowledgeOutcome, string> = {
  acknowledged: "acknowledged",
  preconditionFailed: "changed elsewhere",
  conflict: "already handled",
  notFound: "no longer exists",
};

const outcomeOrder: readonly BatchAcknowledgeOutcome[] = [
  "acknowledged",
  "preconditionFailed",
  "conflict",
  "notFound",
];

/** One alert the batch did not acknowledge, with the reason in the user's words. */
export interface BatchMiss {
  id: string;
  title: string;
  outcome: Exclude<BatchAcknowledgeOutcome, "acknowledged">;
  detail: string | null;
}

/** What a batch acknowledge did, for the queue's notice. */
export interface BatchSummary {
  /** One line: "3 acknowledged, 1 changed elsewhere — refreshed". */
  text: string;
  acknowledged: number;
  /** The alerts it did not acknowledge, in the order they were sent. */
  misses: BatchMiss[];
}

/**
 * Sums up the per-item outcomes of `POST /v1/alerts:batchAcknowledge` (one per item, in request order): the count of
 * each outcome, in a fixed order, and " — refreshed" when some alert was not acknowledged, because the queue has been
 * read again and shows those alerts as they are now. `alerts` names the alerts by their titles.
 */
export function summarizeBatch(
  results: readonly BatchAcknowledgeAlertResult[],
  alerts: readonly Pick<AlertResponse, "id" | "title">[],
): BatchSummary {
  const counts = new Map<BatchAcknowledgeOutcome, number>();
  const misses: BatchMiss[] = [];
  for (const result of results) {
    counts.set(result.outcome, (counts.get(result.outcome) ?? 0) + 1);
    if (result.outcome !== "acknowledged") {
      misses.push({
        id: result.id,
        title:
          alerts.find((alert) => alert.id === result.id)?.title ?? result.id,
        outcome: result.outcome,
        detail: result.detail,
      });
    }
  }
  const parts = outcomeOrder.flatMap((outcome) => {
    const count = counts.get(outcome) ?? 0;
    return count === 0
      ? []
      : [`${String(count)} ${batchOutcomeLabels[outcome]}`];
  });
  return {
    text: parts.join(", ") + (misses.length > 0 ? " — refreshed" : ""),
    acknowledged: counts.get("acknowledged") ?? 0,
    misses,
  };
}
