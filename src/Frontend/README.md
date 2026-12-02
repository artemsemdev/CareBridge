# CareBridge web (v2 SPA)

The v2 single-page app ([#51](https://github.com/artemsemdev/CareBridge/issues/51)): React 19 with the React Compiler,
TypeScript (strict, `noUncheckedIndexedAccess`), Vite 8, Tailwind CSS 4 and pnpm. Stack and version policy:
[ADR-015](../../docs/decisions/015-technology-stack-and-version-policy.md). The legacy v0.6 SPA in
`src/web/carebridge-ui` keeps running until the frontend cutover.

The folder is `src/Frontend`, not `src/Web` as the issue says: `src/web` (the legacy SPA) already exists, and on the
case-insensitive macOS and Windows file systems `src/Web` would be the same folder.

## Run it

Prerequisites: Node.js 24 or 26 (LTS) and pnpm. The exact pnpm version is pinned in `package.json`
(`packageManager`). Install pnpm through corepack, which downloads that version and checks its hash:
`npm install --global corepack && corepack enable pnpm` (Node.js 25 and later no longer bundle corepack).

```bash
cd src/Frontend
pnpm install
pnpm dev            # Vite dev server on http://localhost:5173
```

Or run it with the whole stack from the repository root with `aspire run`: the AppHost starts it as the `web`
resource and installs the packages first ([local development](../../docs/developer/local-development.md)). Open it
through the BFF at https://localhost:7100, which proxies the dev server (hot reload included) and adds the sign-in.

| Script                              | What it does                                                                                                                                         |
| ----------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------- |
| `pnpm dev`                          | Vite dev server with Fast Refresh                                                                                                                    |
| `pnpm build`                        | Type-check, then the production build into `dist/`                                                                                                   |
| `pnpm preview`                      | Serves `dist/` locally                                                                                                                               |
| `pnpm lint`                         | ESLint (typescript-eslint `strict-type-checked` + `stylistic-type-checked`, React Hooks, React Compiler and TanStack Query rules); any warning fails |
| `pnpm typecheck`                    | `tsc -b` with TypeScript 7                                                                                                                           |
| `pnpm test`                         | Vitest: every test once                                                                                                                              |
| `pnpm test:watch`                   | Vitest in watch mode: re-runs the tests affected by each change                                                                                      |
| `pnpm test:coverage`                | Every test with V8 coverage and the coverage gates; reports in `coverage/`                                                                           |
| `pnpm format` / `pnpm format:check` | Prettier (with the Tailwind CSS class sorter) writes / checks every file                                                                             |
| `pnpm api:generate`                 | Regenerates the typed API client and its MSW handlers from the OpenAPI documents in `openapi.config.ts` (see "API client")                           |
| `pnpm api:check`                    | Regenerates into a temporary folder and fails if the committed client is out of date                                                                 |

CI runs `pnpm install --frozen-lockfile`, `api:check`, `lint`, `typecheck`, `format:check`, `test:coverage` and
`build` in the `web` job, a required check.

## Layout

```text
src/
├── main.tsx            Entry point: mounts <App /> into #root
├── app/                The app itself: root component, providers, global CSS (Tailwind)
├── features/           One folder per bounded context (see features/README.md)
├── shared/             Code shared by features: ui, api, lib (see shared/README.md)
└── test/               Test utilities and the Vitest setup, used by tests only (see "Tests")
```

Tests sit next to the code they test (`App.tsx` → `App.test.tsx`).

Import from `src` with the `@/` alias (`import { App } from "@/app/App"`). It is defined twice and must stay in sync:
`paths` in `tsconfig.app.json` and `resolve.alias` in `vite.config.ts`.

Tailwind CSS 4 is configured in CSS (`src/app/index.css`); there is no `tailwind.config.js` or PostCSS config.

## Tests

Vitest 5 runs the unit and component tests in jsdom, with React Testing Library, user-event, the jest-dom matchers,
MSW for the API and axe-core for accessibility ([#55](https://github.com/artemsemdev/CareBridge/issues/55)). How to
write them: [how to write tests §8](../../docs/testing/how-to-write-tests.md#8-frontend-tests-the-v2-spa).

| File                                                 | Role                                                                                                     |
| ---------------------------------------------------- | -------------------------------------------------------------------------------------------------------- |
| `vitest.config.ts`                                   | Extends `vite.config.ts` (so the React Compiler and the `@` alias apply in tests), jsdom, coverage       |
| `coverage-thresholds.ts`                             | The line coverage gates: 70 % on `src/features/**` (ADR-019), 60 % on all of `src`                       |
| `tsconfig.test.json`                                 | Type-checks the tests and `src/test` apart from the app, so the test-only types never reach the app code |
| `src/test/setup.ts`                                  | Runs before every test file: jest-dom and axe matchers, MSW server lifecycle, cleanup after every test   |
| `src/test/render.tsx`                                | `renderWithProviders`: renders inside `AppProviders` with a fresh query cache; returns `user`            |
| `src/test/query-client.tsx`                          | `createTestQueryClient` (the app's defaults, no retries) and `createQueryWrapper` for `renderHook`       |
| `src/test/msw/handlers.ts`, `src/test/msw/server.ts` | The default MSW handlers (features' and the ones generated from OpenAPI) and the Node server             |
| `src/test/axe.ts`                                    | `axe()` and the `toHaveNoViolations` matcher                                                             |
| `scripts/coverage-summary.ts`                        | Markdown coverage summary for CI (`node scripts/coverage-summary.ts` after `pnpm test:coverage`)         |

Choices worth knowing:

- **Explicit imports, no globals.** Tests import `describe`, `it`, `expect` and `vi` from `vitest`, so ESLint's
  type-aware rules see real types. Testing Library's automatic cleanup needs globals, so `src/test/setup.ts` calls
  `cleanup()` itself.
- **jsdom, not happy-dom.** jsdom is what React Testing Library, user-event and axe-core are developed and tested
  against. Neither has layout: color contrast and screenshots are checked in a real browser (Storybook, #52;
  Playwright, #56).
- **MSW 3.** A request without a handler fails the test (`onUnhandledFrame: "error"`; MSW 2 called the option
  `onUnhandledRequest`).
- **axe-core directly, not `vitest-axe`.** `vitest-axe` has had no stable release since 0.1.0 (2022); its 1.0
  pre-releases date from January 2025 and pull in Vitest 3 packages. The matcher is twenty lines in `src/test/axe.ts`.
  `color-contrast` is off in jsdom, which cannot compute colors.
- **Coverage.** V8 coverage of every file under `src` except `main.tsx`, the tests, `src/test`, the test-only
  `testing/` folders, stories, type-only files and the generated API client; files no test imports count as 0 %. Until
  `src/features` holds a file, its gate matches nothing and Vitest checks nothing for it; the CI summary says so.
  Branch numbers include the React Compiler's memoization branches, which is why the gates are on lines.
- **Pre-commit.** lefthook's `test-web` job runs `vitest related --run` on the staged `.ts`/`.tsx` files.

## API client

The SPA calls the bounded contexts only through the BFF, on its own origin under `/api/<context>/...`
([ADR-018](../../docs/decisions/018-identity-oidc-bff.md)), with a client generated from each context's OpenAPI
document ([#53](https://github.com/artemsemdev/CareBridge/issues/53)). The details are in
[src/shared/api/README.md](src/shared/api/README.md); the conventions for features (query keys, `queryOptions`,
mutations, errors) in [src/features/README.md](src/features/README.md).

- **Generated, committed, checked.** `pnpm api:generate` runs [openapi-typescript](https://openapi-ts.dev/) on every
  document listed in `openapi.config.ts` and writes `src/shared/api/generated/<context>.ts` (types, plus the
  context's [openapi-fetch](https://openapi-ts.dev/openapi-fetch/) client) and MSW handlers built from the
  documents' examples. `pnpm api:check` fails CI when the committed files are out of date.
- **No hand-written API types.** Features import request and response types from
  `@/shared/api/generated/<context>`; ESLint rejects types named `*Dto`, `*Request` or `*Response` and other routes
  to API shapes (`apiContractRules` in `eslint.config.js`). A breaking API change therefore fails `pnpm typecheck`
  once regenerated.
- **Every request** is same-origin (`credentials: "same-origin"`) and carries `X-CSRF: 1`. A failure throws a typed
  `ApiError` built from the RFC 9457 problem details (`UnauthorizedError` for a `401`), or a `NetworkError`.
- **TanStack Query 5** caches the server state (`AppProviders`), with `createQueryClient`'s defaults: a 30 s
  `staleTime`, retries for network errors and `408`/`429`/`502`/`503`/`504` only, none for mutations.

### Adding a bounded context

1. The context's build commits its OpenAPI snapshot to `contracts/openapi/<context>.v1.json`
   ([API conventions §6](../../docs/developer/api-conventions.md#openapi-snapshots-for-the-spa)).
2. Add one line to `apiContexts` in `openapi.config.ts`:
   `{ name: "care-management", source: "../../contracts/openapi/care-management.v1.json" }`. The name is the BFF route
   segment, in kebab-case.
3. Run `pnpm api:generate` and commit `src/shared/api/generated`. The context's types and its client
   (`careManagementApi`) are ready to import, and its MSW handlers are registered for every test.
4. When the context's API changes, update its snapshot, run `pnpm api:generate` again and fix what `pnpm typecheck`
   reports.

Until the first context exists (M3), the pipeline runs on the `carebridge-context` template's sample API
(`src/shared/api/__fixtures__/sample-context.v1.json`, marked as an example everywhere it appears).

## TypeScript 7 and typescript-eslint

`pnpm typecheck` (and so `pnpm build`) runs TypeScript **7.0** (the native `tsc`). ESLint runs on **TypeScript 6.0**:

- TypeScript 7.0 ships no compiler API (7.1 is expected to bring a new one), and typescript-eslint 8.74, the current
  release, supports `typescript >=4.8.4 <6.1.0`. Its type-aware rules load the API with `require("typescript")`.
- So, as the [TypeScript 7.0 announcement](https://devblogs.microsoft.com/typescript/announcing-typescript-7-0/)
  recommends, both are installed with npm aliases:
  - `typescript` is `npm:@typescript/typescript6`, Microsoft's package that re-exports the TypeScript 6 API (and
    provides a `tsc6` command). typescript-eslint gets 6.0 through it.
  - `@typescript/tsc7` is `npm:typescript@7`, which provides the `tsc` command.
- The announcement names the TypeScript 7 alias `@typescript/native`. typescript-eslint 8.74 declares an optional
  peer dependency of that name for its experimental tsgo backend, which needs TypeScript 7.1, so pnpm would report
  7.0 as an unmet peer. The alias is therefore called `@typescript/tsc7`. The `@typescript` scope belongs to
  Microsoft, so the name cannot be taken by another package.
- Both compilers read the same `tsconfig` files, which use only options that TypeScript 6 and 7 both accept (no
  `baseUrl`, explicit `types`).
- Dependabot may not propose updates for aliased packages. If the two aliases fall behind, update them by hand with
  `pnpm update typescript @typescript/tsc7`.

Moving to TypeScript 7 only, once typescript-eslint supports it (watch its
[dependency versions](https://typescript-eslint.io/users/dependency-versions) page):

1. `pnpm remove @typescript/tsc7` and `pnpm add -D typescript@^7` (replaces the alias).
2. Update typescript-eslint to the release that supports TypeScript 7.
3. Run `pnpm install`, `pnpm lint`, `pnpm typecheck` and `pnpm build`, then remove this section.

## Supply-chain settings

pnpm 12 reads its settings from `pnpm-workspace.yaml` (each one is explained there):

- `minimumReleaseAge: 10080`: only versions published at least 7 days ago are installed, the same cooldown as
  Dependabot. pnpm picks the newest version in range that is old enough, and fails when there is none (for example
  `pnpm add vite@<a version released yesterday>`). A frozen install checks every lockfile entry again.
- `trustPolicy: no-downgrade`: a version published with weaker trust evidence than its predecessors fails the install.
- `strictPeerDependencies: true`: peer dependency mismatches fail the install. The one accepted mismatch,
  `peerDependencyRules`, lets openapi-typescript 7.13 (which declares `typescript: ^5.x`) use TypeScript 6.
- `allowBuilds: {}`: no dependency may run install scripts. pnpm 12 blocks them by default and fails on any package
  that has one and is not approved here.
- `pmOnFail: ignore`: keeps `pnpm-lock.yaml` a single YAML document, which GitHub's dependency graph (and so the
  `dependency-review` check) can read. pnpm's default would add a second document that records pnpm's own version.
  pnpm is pinned instead by `packageManager` in `package.json`, with the SHA-512 of its tarball, which corepack
  verifies.

Commit `pnpm-lock.yaml` with every dependency change. CI installs with `--frozen-lockfile`, which fails when the
lockfile does not match `package.json`. Dependabot proposes updates weekly (`.github/dependabot.yml`).

## Production hosting

In production the BFF ([ADR-018](../../docs/decisions/018-identity-oidc-bff.md), [#49](https://github.com/artemsemdev/CareBridge/issues/49))
serves the `pnpm build` output from the same origin as the API, so the browser needs no CORS and keeps only the BFF's
session cookie. Locally, Aspire runs the Vite dev server instead, and the BFF proxies it.

- **How the build gets there.** `aspire publish`/`deploy` builds this project (`pnpm build`) and copies `dist/` into
  the BFF's container image under `wwwroot` (`PublishWithContainerFiles` in the AppHost). There is no separate web
  app or static-site host in Azure.
- **Caching.** Files under `/assets/` carry a content hash in their name and are served with
  `Cache-Control: public, max-age=31536000, immutable`. `index.html` and every other file are served with
  `Cache-Control: no-cache`, so a deployment is picked up on the next navigation.
- **Client-side routes.** Any path without a file extension that is not `/api`, `/bff` or a health endpoint returns
  `index.html`, so React Router handles deep links. A missing file (a path with an extension) is `404`, never
  `index.html`.
- **Content Security Policy.** `default-src 'self'; script-src 'self'; style-src 'self'`, and no inline scripts or
  styles. Vite's production build emits none; keep it that way: no inline `<script>`, no `style` attributes set from
  HTML strings, no third-party origins. Images and fonts may be `data:` URLs (Vite inlines small assets). See the
  [BFF README](../Bff/CareBridge.Bff/README.md) for the full policy.
- **Calling the BFF.** Use relative URLs (`/api/{context}/...`, `/bff/user`), send `X-CSRF: 1` on every request and
  `credentials: 'same-origin'` (the default). On `401`, navigate to `/bff/login?returnUrl=<current path>`; never
  follow it with `fetch`. Sign out with `POST /bff/logout` (with `X-CSRF: 1`), then navigate to the `logoutUrl` in its
  JSON response, which ends the session at the identity provider too. The API client in #53 wraps this.
