/**
 * Creates the query key factory of one resource of a bounded context, following the hierarchy that TanStack Query's
 * partial matching relies on:
 *
 * ```text
 * all          [context, resource]                      invalidate everything about the resource
 * lists()      [context, resource, "list"]              invalidate every list, whatever its filters
 * list(f)      [context, resource, "list", filters]     one list
 * details()    [context, resource, "detail"]            every single item
 * detail(id)   [context, resource, "detail", id]        one item
 * ```
 *
 * A feature declares one factory per resource (`export const caseKeys = createQueryKeys<CaseFilters>("care-management",
 * "cases")`) and uses it in its `queryOptions` and in the invalidations of its mutations; no key is written by hand.
 * Filters are part of the key, so they must be serializable (plain objects, strings, numbers, booleans, arrays).
 */
export function createQueryKeys<Filters extends object = Record<string, never>>(
  context: string,
  resource: string,
) {
  const all = [context, resource] as const;
  return {
    all,
    lists: () => [...all, "list"] as const,
    list: (filters: Filters) => [...all, "list", filters] as const,
    details: () => [...all, "detail"] as const,
    detail: (id: string) => [...all, "detail", id] as const,
  };
}
