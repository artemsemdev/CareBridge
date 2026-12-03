import { createFileRoute } from "@tanstack/react-router";
import { requireNavAccess } from "@/app/routing/guards";
import { alertQueueSearchSchema } from "@/features/monitoring";
import { AlertQueuePage } from "@/features/monitoring/alerts/AlertQueuePage";

/**
 * `/alerts?status=&severity=&type=&escalated=&caseId=`: the alert queue (#75), for `alerts.read`. The search params are
 * the queue's filters, validated by the feature's schema; the order is always the API's triage order.
 */
export const Route = createFileRoute("/alerts")({
  staticData: { breadcrumb: "Alerts" },
  validateSearch: alertQueueSearchSchema,
  beforeLoad: (options) => requireNavAccess("alerts", options),
  component: AlertQueuePage,
});
