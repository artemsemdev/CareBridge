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
resource and installs the packages first ([local development](../../docs/developer/local-development.md)).

| Script                              | What it does                                                                                                                         |
| ----------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------ |
| `pnpm dev`                          | Vite dev server with Fast Refresh                                                                                                    |
| `pnpm build`                        | Type-check, then the production build into `dist/`                                                                                   |
| `pnpm preview`                      | Serves `dist/` locally                                                                                                               |
| `pnpm lint`                         | ESLint (typescript-eslint `strict-type-checked` + `stylistic-type-checked`, React Hooks and React Compiler rules); any warning fails |
| `pnpm typecheck`                    | `tsc -b` with TypeScript 7                                                                                                           |
| `pnpm format` / `pnpm format:check` | Prettier (with the Tailwind CSS class sorter) writes / checks every file                                                             |

CI runs `pnpm install --frozen-lockfile`, `lint`, `typecheck`, `format:check` and `build` in the `web` job.

## Layout

```text
src/
├── main.tsx            Entry point: mounts <App /> into #root
├── app/                The app itself: root component, providers, global CSS (Tailwind)
├── features/           One folder per bounded context (see features/README.md)
└── shared/             Code shared by features: ui, api, lib (see shared/README.md)
```

Import from `src` with the `@/` alias (`import { App } from "@/app/App"`). It is defined twice and must stay in sync:
`paths` in `tsconfig.app.json` and `resolve.alias` in `vite.config.ts`.

Tailwind CSS 4 is configured in CSS (`src/app/index.css`); there is no `tailwind.config.js` or PostCSS config.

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
- `strictPeerDependencies: true`: peer dependency mismatches fail the install.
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
session cookie. Locally, Aspire runs the Vite dev server instead.
