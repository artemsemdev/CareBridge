# Diagrams

CareBridge diagrams are **diagrams-as-code**. Every final diagram in this repository is produced with
[Archify](https://github.com/tt-a1i/archify): a JSON source that is reviewed like code, rendered into a
self-contained, explorable HTML page, and checked by Archify's validation gates. Components link to
the source files that back them, pinned to a specific commit, so a reader can verify each claim.

## Tooling

| Item | Value |
|---|---|
| Archify version | **3.3.4** (`package.json` / `skill-release.json` of the installed skill, stable channel) |
| Installation | Project-scoped for Claude Code, not global: `npx skills add https://archify.si --skill archify --skill archify-pr --agent claude-code --copy` |
| Pinning | `skills-lock.json` at the repository root pins the content digests of the `archify` and `archify-pr` skills |
| Location | `.claude/skills/archify/` (gitignored; reinstall with the command above, then compare against `skills-lock.json`) |
| Requirements | Node.js 18+, Google Chrome or Chromium for the browser gate and image export |

Verify the installation with `node .claude/skills/archify/bin/archify.mjs doctor`.

## Folder convention

```text
docs/diagrams/
  README.md                          this file
  <area>/<name>.<type>.json          Archify source (type = architecture, sequence, dataflow, lifecycle, erd, ...)
  <area>/<name>.<type>.html          rendered, self-contained viewer (light/dark, source links)
  <area>/<name>-diagnosis.html       Archify Code Analysis report (offline HTML)
docs/images/<area>/<name>.png        PNG/WebP exports for the README, docs site and case study
```

- Each diagram gets one `<name>.<type>.json` source and its `<name>.<type>.html` render, side by side.
- Repository-backed diagrams set `meta.repository` (URL + 40-character commit) and give each component
  `sources` with repository-relative paths and line ranges. Regenerate after the pinned code changes.
- Static exports live in `docs/images/`, never next to the sources.
- Archify writes delivery, finalize and browser-check receipts with absolute local paths. They are
  ignored by `docs/diagrams/.gitignore` and are recreated on every `finalize`.

## Regenerate and validate

Run all commands from the repository root (`A=.claude/skills/archify/bin/archify.mjs`).

```bash
# Render and pass every gate (schema + layout validation, deliver, strict provenance check, real-browser check)
node $A finalize architecture docs/diagrams/legacy/v0.6-architecture.architecture.json \
  docs/diagrams/legacy/v0.6-architecture.architecture.html \
  --repo-root . --quality showcase --out-dir .archify/review --json

# Individual gates, when you need them
node $A validate architecture docs/diagrams/legacy/v0.6-architecture.architecture.json --quality showcase --repo-root .
node $A check docs/diagrams/legacy/v0.6-architecture.architecture.html --require-provenance

# Static exports (Archify SVG export, then rasterize with headless Chrome at 2x)
node .claude/skills/archify/bin/export-svg.mjs docs/diagrams/legacy/v0.6-architecture.architecture.html .archify/v0.6-architecture.light.svg light
node .claude/skills/archify/bin/export-svg.mjs docs/diagrams/legacy/v0.6-architecture.architecture.html .archify/v0.6-architecture.dark.svg dark

# Architecture Diagnosis (Code Analysis) of the v0.6 SPA, deleted at #89: run it in a checkout of the v0.6-legacy tag
node $A code-analysis prepare src/web/carebridge-ui --out .archify/spa-analysis --language ts --locale en
# -> .archify/spa-analysis/analysis/repo.analysis.html, copied to docs/diagrams/legacy/v0.6-spa-diagnosis.html
```

`--repo-root .` makes Archify verify every cited path and line range against the committed bytes at the
pinned revision. `finalize` exits non-zero if any gate fails.

The committed diagnosis report embeds a "Recheck after edits" command. Archify writes it with absolute
local paths, so the committed copy replaces it with the repo-relative command shown above. Nothing else
in the report was changed.

### Code Analysis covers JS/TS, not C#

Archify Code Analysis supports JavaScript/TypeScript, Python, Java, Go, Rust and C/C++, but **not C#**.
It therefore runs on the React SPA only. The .NET service boundaries are enforced by **ArchUnitNET**
tests instead (see the v2 test strategy in [`docs/v2/rewrite-plan.md`](../v2/rewrite-plan.md)).

## Index

| Diagram | Type | Source | Render | Export | Pinned commit |
|---|---|---|---|---|---|
| v0.6 as-is architecture (the "before") | architecture | [json](legacy/v0.6-architecture.architecture.json) | [html](legacy/v0.6-architecture.architecture.html) | [png](../images/legacy/v0.6-architecture.png), [dark png](../images/legacy/v0.6-architecture-dark.png) | `0296234` |
| v0.6 SPA Architecture Diagnosis | code analysis | [findings](legacy/v0.6-spa-diagnosis.findings.json), [module graph](legacy/v0.6-spa-diagnosis.module-graph.json) | [html](legacy/v0.6-spa-diagnosis.html) | [png](../images/legacy/v0.6-spa-diagnosis.png) | working tree at `0296234` (clean) |

The v2 diagrams planned in [`docs/v2/rewrite-plan.md` section 7](../v2/rewrite-plan.md#7-archify-diagram-plan) will be added here as they land.

## Legacy baseline (v0.6)

These diagrams are historical: they record the v0.6 code as the rewrite found it. That code was deleted context by
context at the strangler-fig cutovers, the last of it at [#89](https://github.com/artemsemdev/CareBridge/issues/89);
the tag [`v0.6-legacy`](https://github.com/artemsemdev/CareBridge/releases/tag/v0.6-legacy) keeps it.

![CareBridge v0.6 as-is architecture](../images/legacy/v0.6-architecture.png)

The v0.6 diagram shows the React SPA, the mock-auth middleware, the hand-rolled Gateway/BFF, the nine
services with their SQL Server databases (and the two in-memory stores), the RabbitMQ topic exchange
`carebridge.events` with every publish and subscribe flow, and Azurite. The problem spots are marked
with the finding IDs from [`docs/v2/rewrite-plan.md` section 2.3](../v2/rewrite-plan.md#23-findings):

| Finding | Where it shows on the diagram |
|---|---|
| **F9**: synchronous HTTP inside event flows | The two red dashed arrows between Care-Gap Engine and Care Plan Service. Care Plan's `TaskCompletedHandler` called `GET /api/v1/alerts/{id}` while it handled a `TaskCompleted` event, and Care-Gap's `MilestoneScanBackgroundService` polled `GET /api/v1/care-plans?status=Active` every 15 minutes. Both were deleted with the Care Plan Service at the care-management cutover ([#68](https://github.com/artemsemdev/CareBridge/issues/68)), and the care-management context that replaced it consumes coordination's completion events instead; the diagram keeps the v0.6 baseline. |
| **F2**: mock authentication | The red "Mock auth middleware" node between the SPA and the gateway. `Auth:UseMockAuth` defaults to `true`, and no service authenticates. |
| **F4**: best-effort publish, no outbox | RabbitMQ subtitle. Every service commits to SQL, then publishes in a `try/catch` that swallows failures. |
| **F3**: no dead-letter queue | RabbitMQ subtitle. `x-retry-count` is read but never written, so failing messages requeue forever. From [#168](https://github.com/artemsemdev/CareBridge/issues/168) until the legacy bus was deleted at #89, the legacy consumer retried a failing message 3 times and then moved it to `<queue>.dlq`; the diagram keeps the v0.6 baseline. v2 dead-letters through Wolverine ([ADR-016](../decisions/016-messaging-wolverine-outbox.md)). |
| **F5**: in-memory audit and read models | The "Audit store" and "Read models" nodes (F5, in-memory, lost on restart). |
| **F13**: hand-rolled proxy | Gateway subtitle (forces `application/json`, drops `Location`/`ETag`). |

The viewer also has four guided views (F9, F2, F5, F4) that focus the relevant components.

## SPA Architecture Diagnosis (v0.6)

![Archify Code Analysis of carebridge-ui](../images/legacy/v0.6-spa-diagnosis.png)

Scope: `src/web/carebridge-ui`, TypeScript adapter (`typescript@5.9.3`), 16 files, 105 functions,
8 modules, 25 resolved file dependencies. Rules run: import cycles, module cycles, hubs, concentration,
internal leaks and function complexity. Duplicate code and boundary rules were not configured.
Result: **6 findings, 0 errors** (1 warning, 5 info).

Top findings:

1. **Concentration (warning).** `src/pages` holds 67% of all source lines (1,635 of 2,455 in 6 files).
   The pages contain data fetching, mapping and presentation together.
2. **Hotspot: `CaseDetailPage`.** The file has 680 lines. The `CaseDetailPage` component has cyclomatic
   complexity 24 across 237 lines, and `getObservationSeverity` in the same file has complexity 16 in
   24 lines (hard-coded clinical thresholds in the UI).
3. **Hotspot: `AuditPage`.** Cyclomatic complexity 23 across 209 lines. `CaseTimeline` follows with 18
   across 137 lines.
4. **Coupling.** The strongest module edge is `pages → api` (12 imports). Pages call the hand-written
   `api/client.ts` and `api/types.ts` directly, with no feature or hook layer between them. `src/pages`
   has no entry file: `App.tsx` imports all 6 page files directly (internal-leak signal).
5. **No cycles.** Zero import cycles and zero module cycles. The problems are size, concentration and
   missing layering, not tangled dependencies.

These are static maintenance signals, not proof of defects. They feed the v2 SPA rewrite (feature
folders, generated API client, tests), and the v2 "after" diagnosis will be compared against this baseline.
`CasesPage`, `CaseDetailPage` and `CaseTimeline` were deleted at the care-management cutover (#68);
the v2 SPA's case list and case detail pages replace them. `AlertsPage` was deleted at the monitoring
cutover (#76); the v2 SPA's alert queue and the case page's observations tab replace it. `TasksPage`
was deleted at the coordination cutover (#83); the v2 SPA's work queue (#82) replaces it. The numbers
above are the baseline at `0296234`.
