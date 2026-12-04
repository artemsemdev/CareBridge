// The Monitoring feature's public surface (src/features/README.md): what route options and other features need. The
// case page (care-management) keeps the Observations tab's time range in its search params, so the ranges are here.
//
// The tab itself (`observations/ObservationsTab`) is not exported here: the case page imports it from its own module,
// as a route file imports its page, so that it stays in the case page's chunk. Exported from here, it would land in
// the main bundle along with the search schema that needs the ranges.
export {
  alertKeys,
  alertQueueQueryOptions,
  alertSummaryQueryOptions,
  caseAlertsQueryOptions,
  invalidateAlerts,
} from "@/features/monitoring/api/alerts";
export {
  isOwnObservation,
  markOwnObservation,
} from "@/features/monitoring/api/own-observations";
export type { AlertListParams } from "@/features/monitoring/api/alerts";
export { alertQueueSearchSchema } from "@/features/monitoring/alerts/alert-queue-search";
export type { AlertQueueSearch } from "@/features/monitoring/alerts/alert-queue-search";
export { alertNavCount } from "@/features/monitoring/components/alert-nav-count";
export {
  caseObservationsQueryOptions,
  observationKeys,
  recordObservationMutationOptions,
} from "@/features/monitoring/api/observations";
export {
  observationTypeKeys,
  observationTypesQueryOptions,
} from "@/features/monitoring/api/observation-types";
export {
  defaultObservationRange,
  observationRanges,
  toRangeParam,
} from "@/features/monitoring/observations/observation-range";
export type { ObservationRange } from "@/features/monitoring/observations/observation-range";
