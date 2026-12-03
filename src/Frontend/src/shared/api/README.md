# API client

The typed API client of the SPA ([#53](https://github.com/artemsemdev/CareBridge/issues/53)). Every request and
response type comes from the OpenAPI documents of the bounded contexts; nothing here or in a feature declares an API
type by hand. How features use it: [features/README.md](../../features/README.md).

| File                       | What it holds                                                                                                                                                          |
| -------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `client.ts`                | `createApiClient` (openapi-fetch, `credentials: "same-origin"`, base `/api/<context>`), `csrfMiddleware` (`X-CSRF: 1`), `errorMiddleware`, `unwrap`, `unwrapVersioned` |
| `api-error.ts`             | `ApiError` (problem details as typed fields), `UnauthorizedError` (`401`), `NetworkError` (no response)                                                                |
| `problem-details.ts`       | The `ProblemDetails` type and `parseProblemDetails`                                                                                                                    |
| `error-mapping.ts`         | `toFormErrors` (validation errors → field errors) and `toErrorNotice` (any error → toast text)                                                                         |
| `query-client.ts`          | `createQueryClient` (defaults, retry policy, `onUnauthorized` hook) and `shouldRetry`                                                                                  |
| `query-keys.ts`            | `createQueryKeys`, the key factory every feature uses                                                                                                                  |
| `submission-key.ts`        | `SubmissionKey`: one `Idempotency-Key` per form submission, reused when the user retries it (case intake, recording an observation)                                    |
| `index.ts`                 | The public surface: `import { unwrap, ApiError, createQueryKeys } from "@/shared/api"`                                                                                 |
| `generated/`               | **Generated, committed, never edited**: `<context>.ts` (types and the context's client) and `testing/` (MSW handlers)                                                  |
| `__fixtures__/`            | OpenAPI documents that are not a real context's snapshot: the template's `sample-context.v1.json`                                                                      |
| `examples/sample-context/` | **Example only**: the conventions applied to the sample context, compiled and tested. Delete it with the sample once real contexts exist                               |
| `testing/bff.ts`           | Test-only: `rejectWithoutCsrfHeader` (the BFF's CSRF check, used by the generated handlers) and `problemResponse` for `server.use(...)` overrides                      |

## Generation

```bash
pnpm api:generate   # regenerates src/shared/api/generated from openapi.config.ts (and removes stale files)
pnpm api:check      # regenerates into a temporary folder and fails on any difference (CI, the web job)
```

`scripts/api/generate.ts` reads each entry of `openapi.config.ts` and writes:

- `generated/<context>.ts`: [openapi-typescript](https://openapi-ts.dev/) output (`paths`, `components`,
  `operations`, and every schema under its own name, such as `GetExampleItemResponse`), followed by the context's
  client, `export const <context>Api = createApiClient<paths>("<context>")`;
- `generated/testing/<context>.handlers.ts`: the MSW handlers (see "MSW handlers" below);
- `generated/testing/index.ts`: `generatedHandlers`, every context's handlers, which `src/test/msw/handlers.ts`
  registers.

The service's paths start with `/api/v1/...`; the BFF serves the context under `/api/<context>/...` (ADR-018). The
generator removes the service's `/api` prefix from the paths (`servicePathPrefix` in the config), so the generated
`paths` read `/v1/...` and the client's base URL supplies `/api/<context>`. The files are formatted with the app's
Prettier config, so `pnpm format:check` passes on them; ESLint and coverage skip the folder.

## The client

```ts
import { unwrap } from "@/shared/api";
import { sampleContextApi } from "@/shared/api/generated/sample-context";

const item = await unwrap(
  sampleContextApi.GET("/v1/example-items/{id}", {
    params: { path: { id } },
    signal,
  }),
);
```

- The path, its parameters, the body and the result are all typed from the OpenAPI document.
- `credentials: "same-origin"`: the browser sends the BFF's `__Host-` session cookie and sends no credentials to
  any other origin. The base URL is the page's own origin plus `/api/<context>`.
- `X-CSRF: 1` is added to every request ([ADR-018](../../../../../docs/decisions/018-identity-oidc-bff.md) §1: the
  BFF answers `401` without it).
- A call either returns the success body or throws. `errorMiddleware` turns every response outside 2xx into an
  `ApiError` and a failed `fetch` into a `NetworkError`; a cancelled request keeps its `AbortError`. `unwrap`
  narrows the result to the success body.
- `unwrapVersioned` returns `{ data, etag }`: the success body and its `ETag` header (`null` without one), for a
  resource under optimistic concurrency. The client sends the ETag back in `If-Match` with its next change; the API
  answers `428` without it and `412` when the resource changed since (features/README.md, "Optimistic concurrency").

### `ApiError`

| Field      | From                                                                                                       |
| ---------- | ---------------------------------------------------------------------------------------------------------- |
| `status`   | The HTTP status                                                                                            |
| `title`    | The problem's `title`, else the reason phrase                                                              |
| `detail`   | The problem's `detail`; for a `text/plain` body, the text (at most 500 characters); HTML pages are ignored |
| `type`     | The problem's `type`                                                                                       |
| `instance` | The problem's `instance` (the request path)                                                                |
| `traceId`  | The problem's `traceId`, the id the Aspire dashboard and Azure Monitor search by                           |
| `errors`   | The validation map of a `400`/`422` problem, JSON property name → messages (`{}` otherwise)                |
| `problem`  | The parsed problem details, extension members included                                                     |

- `isValidation` is `true` when `errors` has an entry.
- A `401` is an `UnauthorizedError` (a subclass), so the router (#54) can tell an expired session from other errors.
  This layer does not redirect: `createQueryClient({ onUnauthorized })` is where the router plugs in its login
  redirect, for queries and mutations alike.
- `NetworkError` is not an `ApiError`: there is no response. Its `cause` is the original error.

`toFormErrors(error, { fields })` maps a failed submit to `{ fieldErrors, formErrors }`: one message per field
(messages of the same field joined), and the messages that belong to no field the form shows, or the error itself
when it is not a validation problem. It is framework-free; a form library maps it with `setError`.
`toErrorNotice(error)` gives the title and description for a toast: the API's text for a `4xx`, a generic message
and the `traceId` for a `5xx`, and fixed messages for network errors, `401` and `403`.

### The `QueryClient`

`createQueryClient()` (used by `AppProviders`):

- `staleTime` 30 s;
- queries retry (up to 3 times, exponential back-off) only what can succeed later: `NetworkError`, `408`, `429`,
  `502`, `503`, `504`. Other `4xx` and `500` are final;
- mutations never retry: the user retries a write, with the same `Idempotency-Key` where the endpoint takes one;
- `onUnauthorized` runs for every `401` from the query and mutation caches.

The TanStack Query devtools are not installed: `@tanstack/react-query-devtools` depends on solid-js 1.9.20, which
pnpm's `trustPolicy: no-downgrade` rejects (it was published without the provenance of solid-js 2.0). Revisit when a
release passes the policy.

## MSW handlers

`generated/testing/<context>.handlers.ts` has one handler per operation, on the BFF route (`/api/<context>/...`),
answering with the operation's lowest 2xx response:

- The body is the OpenAPI example: the media type's `example`, else its first `examples` entry, else the schema's
  `example`/`examples`, `const`, `default` or first `enum` value. Without any, the generator derives a deterministic
  value from the schema (`"string"`, a fixed UUID and date-time, `1`, `true`, one-item arrays). The .NET documents
  have no examples yet, so the sample's handlers use derived values.
- Each example is checked against the generated response type (`satisfies paths[...]`): an example that does not
  match the schema fails the type check.
- The bodies are exported as `<context>Examples`, keyed by `operationId`, for assertions.
- Every handler first rejects a request without `X-CSRF: 1` with a `401` problem, as the BFF does. So every test
  that goes through them also proves the client sends the header.

The generator is about 250 lines of our own (`scripts/api/msw-handlers.ts`, tested in `scripts/api/msw-handlers.test.ts`):
`msw-auto-mock` generates random data with Faker and its own file layout, and `openapi-msw` only types hand-written
handlers.

## The sample context

No v2 context exists before M3, so the pipeline is proven on the API of the `carebridge-context` template:
`__fixtures__/sample-context.v1.json` is the document its build writes for a context named `SampleContext`
(`artifacts/openapi/SampleContext.json`, unchanged apart from a final newline). `scripts/ci/verify-context-template.sh`
(the `context-template` CI job) compares it with the document of the context it generates, so the fixture cannot drift
from the template. When the template's API changes on purpose, refresh it:

```bash
# From the repository root. The context is generated into a throwaway copy, as verify-context-template.sh does.
copy="$(mktemp -d)"
git ls-files -z | tar -cf - --null -T - | tar -xf - -C "$copy"
dotnet new install templates/carebridge-context --debug:custom-hive "$copy/.hive"
dotnet new carebridge-context -n SampleContext -o "$copy" --debug:custom-hive "$copy/.hive"
dotnet build "$copy/src/Contexts/SampleContext/SampleContext.Api" -p:RestoreLockedMode=false
cp "$copy/artifacts/openapi/SampleContext.json" src/Frontend/src/shared/api/__fixtures__/sample-context.v1.json
(cd src/Frontend && pnpm api:generate)
```

Everything generated from it says `EXAMPLE` in its header, and the code that uses it lives in `examples/`. It is not
a product feature; remove the config entry, the fixture and `examples/` once the first real contexts have taken over
the proof.

## A breaking API change fails the type check

The generated types are the only API types, so a breaking change to a document surfaces in `pnpm typecheck` as soon
as it is regenerated:

1. The backend renames `title` to `name` in `GetExampleItemResponse`, and the snapshot is updated.
2. `pnpm api:check` fails: the committed generated files are out of date.
3. After `pnpm api:generate`, `pnpm typecheck` fails wherever the old shape is used:
   `examples/sample-context/contract.test.ts` pins the sample's shapes with `expectTypeOf`, and any feature code
   reading `item.title` stops compiling.

This was run once on the fixture (rename, regenerate, `tsc -b` fails with
`TS2741: Property 'name' is missing ...` in `contract.test.ts`, revert).
