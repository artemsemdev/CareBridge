import { queryOptions } from "@tanstack/react-query";
import { createQueryKeys, unwrap } from "@/shared/api";
import { monitoringApi } from "@/shared/api/generated/monitoring";

/** The query keys of the observation catalog: `["monitoring", "observation-types", ...]`. */
export const observationTypeKeys = createQueryKeys(
  "monitoring",
  "observation-types",
);

/** The catalog changes only with a deployment of the context (a new rule version), so it is read once an hour. */
const catalogStaleTime = 60 * 60 * 1000;

/**
 * The observation catalog (`GET /v1/observation-types`): every type the context records, in the catalog's order, with
 * its UCUM unit, its plausible range, its threshold bands and its trend rules. The charts draw the bands from it and
 * the record form takes the units and ranges from it, so the screen never keeps a copy of the rules.
 */
export function observationTypesQueryOptions() {
  return queryOptions({
    queryKey: observationTypeKeys.lists(),
    queryFn: async ({ signal }) => {
      const catalog = await unwrap(
        monitoringApi.GET("/v1/observation-types", { signal }),
      );
      return catalog.items;
    },
    staleTime: catalogStaleTime,
  });
}
