// EXAMPLE ONLY, not a product feature. It shows the API conventions of src/features/README.md on the generated
// client of the carebridge-context template's SampleContext (openapi.config.ts), so they are compiled and tested
// before the first real context arrives (M3). Nothing in the app imports it; delete it with the sample context.
import { mutationOptions, queryOptions } from "@tanstack/react-query";
import type { QueryClient } from "@tanstack/react-query";
import { createQueryKeys, unwrap } from "@/shared/api";
import { sampleContextApi } from "@/shared/api/generated/sample-context";
import type { OpenExampleItemRequest } from "@/shared/api/generated/sample-context";

/** The filters of a list, part of its query key. The sample has no list endpoint; a real feature's would be here. */
export interface ExampleItemFilters {
  status?: string;
}

/** 1. One key factory per resource. Every key of the resource comes from here. */
export const exampleItemKeys = createQueryKeys<ExampleItemFilters>(
  "sample-context",
  "example-items",
);

/**
 * 2. One `queryOptions` helper per read. The same object serves `useQuery`, `useSuspenseQuery`, `prefetchQuery` and
 * the router's loaders (#54), and its `queryKey` types `getQueryData`. The response type comes from the OpenAPI
 * document: nothing here is declared by hand.
 */
export function exampleItemQueryOptions(id: string) {
  return queryOptions({
    queryKey: exampleItemKeys.detail(id),
    queryFn: ({ signal }) =>
      unwrap(
        sampleContextApi.GET("/v1/example-items/{id}", {
          params: { path: { id } },
          signal,
        }),
      ),
  });
}

export interface OpenExampleItemVariables {
  request: OpenExampleItemRequest;
  /** One key per submit (`crypto.randomUUID()`), reused if the user retries the same submit (api-conventions §8). */
  idempotencyKey: string;
}

/**
 * 3. One `mutationOptions` helper per write. It invalidates through the key factory exactly what the write changed:
 * a new item changes every list, but no cached detail. `onSuccess` returns the invalidation, so the mutation stays
 * pending until the lists have refetched.
 */
export function openExampleItemMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationKey: [...exampleItemKeys.all, "open"],
    mutationFn: ({ request, idempotencyKey }: OpenExampleItemVariables) =>
      unwrap(
        sampleContextApi.POST("/v1/example-items", {
          body: request,
          params: { header: { "Idempotency-Key": idempotencyKey } },
        }),
      ),
    onSuccess: () =>
      queryClient.invalidateQueries({ queryKey: exampleItemKeys.lists() }),
  });
}
