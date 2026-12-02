# Features

One folder per bounded context, named after the context in kebab-case: `care-management`, `monitoring`,
`coordination`, `notifications`, `audit`, `insights` ([ADR-014](../../../../docs/decisions/014-right-sized-service-decomposition.md)).
A feature folder holds everything its screens need: components, hooks, forms and schemas, its API calls, and the tests
next to the files they test (`*.test.ts(x)`).

```text
src/features/
└── care-management/
    ├── components/
    ├── hooks/
    ├── api/            Query keys, queryOptions and mutationOptions (see "Calling the API")
    ├── testing/        Test-only code: MSW handlers and synthetic data factories (see src/test/msw/handlers.ts)
    └── index.ts        The feature's public surface
```

Rules:

- A feature imports from `@/shared/...` and from other features only through their `index.ts`.
- `@/shared/...` never imports from a feature.
- Code moves to `src/shared` only when a second feature needs it.

The first feature folder arrives with the first context screen (M3). Until then this folder is empty.

## Calling the API

The client of each context is generated from its OpenAPI document (`pnpm api:generate`,
[shared/api/README.md](../shared/api/README.md)). `src/shared/api/examples/sample-context/example-items.ts` applies
every convention below to the template's sample API, with its tests next to it.

**Types come only from the OpenAPI document.** Import them from `@/shared/api/generated/<context>`, where every
schema is exported under its own name. ESLint rejects an interface, type or class named `*Dto`, `*Request` or
`*Response` anywhere in `src`, an import of `openapi-fetch` outside `src/shared/api`, a relative import of generated
code, and imports of OpenAPI fixtures or the legacy SPA (`apiContractRules` in `eslint.config.js`). A type that
exists only in the UI (filters, a view model) takes another name, such as `CaseFilters` or `CaseRow`.

**One key factory per resource** (`api/<resource>-keys.ts` or next to the queries):

```ts
export const caseKeys = createQueryKeys<CaseFilters>(
  "care-management",
  "cases",
);
// all ["care-management","cases"] · lists() · list(filters) · details() · detail(id)
```

Keys are never written by hand, so invalidation by prefix always matches.

**One `queryOptions` helper per read**, used by `useQuery`, `useSuspenseQuery`, `prefetchQuery` and the router's
loaders (#54) alike:

```ts
export function caseQueryOptions(id: string) {
  return queryOptions({
    queryKey: caseKeys.detail(id),
    queryFn: ({ signal }) =>
      unwrap(
        careManagementApi.GET("/v1/cases/{id}", {
          params: { path: { id } },
          signal,
        }),
      ),
  });
}
```

Pass `signal`, so TanStack Query can cancel a request it no longer needs. The result type comes from the document, and
the `queryKey` types `queryClient.getQueryData`.

**One `mutationOptions` helper per write**, which invalidates exactly what the write changed, through the key
factory, and returns the invalidation so the mutation stays pending until the data has refetched:

```ts
export function closeCaseMutationOptions(queryClient: QueryClient) {
  return mutationOptions({
    mutationFn: ({ id, idempotencyKey }: CloseCaseVariables) =>
      unwrap(
        careManagementApi.POST("/v1/cases/{id}/close", {
          params: {
            path: { id },
            header: { "Idempotency-Key": idempotencyKey },
          },
        }),
      ),
    onSuccess: (_, { id }) =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: caseKeys.detail(id) }),
        queryClient.invalidateQueries({ queryKey: caseKeys.lists() }),
      ]),
  });
}
// In the component: useMutation(closeCaseMutationOptions(useQueryClient()))
```

Generate the `Idempotency-Key` once per submit (`crypto.randomUUID()`) and reuse it when the user retries that submit.

**Errors are typed.** A failed call throws `ApiError` (with `status`, `title`, `detail`, `traceId` and the
validation `errors`), `UnauthorizedError` for a `401`, or `NetworkError`. In a form, `toFormErrors(error, { fields })`
gives one message per field plus the form-level messages; elsewhere, `toErrorNotice(error)` gives the toast text.
A `401` is handled once, by the router (#54), through `createQueryClient({ onUnauthorized })`; screens do not
redirect themselves.

**Tests** go through the generated MSW handlers, which answer every operation with its OpenAPI example, and override
one handler with `server.use(...)` where a test needs another answer (an error, an empty list). See
[how to write tests §8](../../../../docs/testing/how-to-write-tests.md#8-frontend-tests-the-v2-spa).
