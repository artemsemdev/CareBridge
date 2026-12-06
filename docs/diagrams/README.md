# Diagrams

CareBridge diagrams are **diagrams-as-code**. Every final diagram in this repository is produced with
[Archify](https://github.com/tt-a1i/archify): a JSON source that is reviewed like code, rendered into a
self-contained, explorable HTML page, and checked by Archify's validation gates. Components link to
the source files that back them, pinned to a specific commit, so a reader can verify each claim. The
[`diagrams` workflow](#ci-the-diagrams-workflow) re-renders every source on each change and fails when a committed
render or export is out of date.

**To browse the diagrams, open the [gallery](gallery.md)**: a preview of each one, linked to its interactive page.
This page is about how they are made and checked; its [index](#index) links every source, render and export.

## Tooling

| Item | Value |
|---|---|
| Archify version | **3.3.4**, the latest stable release (`version` in the skill's `package.json` and `skill-release.json`) |
| Pinning | `scripts/ci/install-archify.sh` pins the release: its version, the commit its tag points to and the sha256 of its `archify.zip` asset. [`skills-lock.json`](../../skills-lock.json) at the repository root records the `computedHash` (content hash of the unpacked skill folder) of `archify` and `archify-pr`; every installation is checked against it. Its `wellKnownDigest` fields record what `archify.si` served at the first install and are not used. |
| Installation | `scripts/ci/install-archify.sh`: downloads `archify` from the [GitHub release](https://github.com/tt-a1i/archify/releases/tag/v3.3.4) asset `archify.zip` (checked against the pinned sha256) and `archify-pr`, which has no release asset, from the `archify-pr/` folder of the Archify repository at the release's commit; checks both folders against `computedHash` and installs them in `.claude/skills/` (gitignored). `scripts/ci/install-archify.sh --check` only verifies an existing installation. `archify.si` is not used: it serves only its current archives and repackaged 3.3.4 after the release. |
| CLI | `node .claude/skills/archify/bin/archify.mjs` (`archify doctor` checks the installation) |
| Requirements | Node.js 18+, `curl`, `unzip`, git 2.35+; Google Chrome or Chromium for the browser gate and the image exports (`ARCHIFY_CHROME` selects the executable) |
| Repository scripts | `scripts/diagrams/render.sh` renders sources, `scripts/diagrams/export-images.mjs` writes the exports, `scripts/ci/verify-diagrams.sh` is the CI check, `scripts/ci/verify-diagrams.test.sh` its negative tests |

```bash
scripts/ci/install-archify.sh
node .claude/skills/archify/bin/archify.mjs doctor
```

### Upgrade Archify

An upgrade is a deliberate pull request, because Archify's version decides the bytes of every render:

1. In `scripts/ci/install-archify.sh`, set `archify_version`, `archify_commit`
   (`gh api repos/tt-a1i/archify/commits/v<version> --jq .sha`) and `archify_zip_sha256` (the `digest` of
   `archify.zip` in `gh release view v<version> --repo tt-a1i/archify --json assets`). Read the
   [release notes](https://github.com/tt-a1i/archify/releases).
2. Unpack the new `archify.zip` and the repository's `archify-pr/` folder at that commit, compute each folder's hash
   with `node scripts/ci/skill-folder-hash.mjs <folder>`, and write them to the `computedHash` fields of
   `skills-lock.json`. `scripts/ci/install-archify.sh` must then install and verify both.
3. Re-render every source with `scripts/diagrams/render.sh --all`, re-export the images (step 7 of
   [Add a diagram](#add-a-diagram)), then run `scripts/ci/verify-diagrams.sh`.
4. Update the version in the table above and commit the lock, the renders and the exports together.

## Folder convention

```text
docs/diagrams/
  README.md                                this file, with the index
  gallery.md                               a preview of each diagram, linked to its render (docs site: Diagrams)
  <area>/<name>.<type>.json                Archify source (type: architecture, workflow, sequence, dataflow,
                                           lifecycle, erd, tree, class, timeline, waterfall)
  <area>/<name>.<type>.html                its render: self-contained viewer, light and dark theme, source links
  <area>/<name>.<type>.story.json          optional guided-story brief for that diagram
  <area>/<name>.<type>.story.html          the render with the story attached
  <area>/<name>-diagnosis.html             Archify Code Analysis report (offline HTML), with its findings and
                                           module graph JSON next to it
docs/images/<area>/
  <name>.png, <name>-dark.png              light and dark PNG exports for the README, docs site and case study
  <name>.webp, <name>-dark.webp            the same as WebP
```

| Area | Holds | Diagram types |
|---|---|---|
| `architecture/` | System context, containers, Azure deployment topology | architecture |
| `runtime/` | Request and event flows between components at run time | sequence, dataflow |
| `domain/` | Aggregate state machines, data models, user workflows | lifecycle, erd, workflow |
| `repository/` | Repository and solution structure | tree |
| `delivery/` | How the rewrite was delivered and how the system performs: roadmap, trace timings, the "after" Code Analysis | timeline, waterfall, code analysis |
| `legacy/` | The v0.6 baseline ([below](#legacy-baseline-v06)); historical, its content no longer changes | architecture, code analysis |

- `<name>` is kebab-case and says what the diagram shows (`system-context`, `discharge-to-care-plan`). The export
  stem is `<name>` without the type.
- Exports live in `docs/images/<area>/`, never next to the sources. They are generated, never hand-drawn.
- Archify's delivery, finalize, browser-check and story-draft receipts record absolute local paths. They are
  ignored by [`docs/diagrams/.gitignore`](.gitignore) and recreated on every render; scratch and review output goes
  to `.archify/` (gitignored too).

## Add a diagram

Follow these steps in order. Run every command from the repository root.

1. **Install the pinned toolchain:** `scripts/ci/install-archify.sh`. Read the skill's
   `.claude/skills/archify/SKILL.md` and the references it points to for your diagram type
   (`references/authoring-defaults.md`, `references/repository-authoring.md`, the schema and example from its
   Type router).
2. **Choose the path:** `docs/diagrams/<area>/<name>.<type>.json`, with the area from the
   [table above](#folder-convention).
3. **Pin the evidence commit.** A repository-backed diagram cites files and line ranges at one commit, and that
   commit must be on `master`: run `git fetch origin && git rev-parse origin/master` and use that 40-character
   SHA. Never pin a commit of your own branch: squash merging discards branch commits, and the citations would
   stop verifying on `master`. Read each cited file at that commit (`git show <sha>:<path>`), not in your working
   tree.
4. **Write the source.** Besides the content, set:

   ```json
   "meta": {
     "title": "…",
     "output": "docs/diagrams/<area>/<name>.<type>.html",
     "locale": "en",
     "quality_profile": "showcase",
     "repository": {
       "url": "https://github.com/artemsemdev/CareBridge.git",
       "provider": "github",
       "link_mode": "web",
       "revision": "<the 40-character SHA from step 3>"
     }
   }
   ```

   `quality_profile` is `showcase` unless the skill says otherwise (a dense first ERD pass may use `standard`);
   the render and CI both use the profile the source declares. Give each primary element its `sources` (at most
   three ranges, repository-relative paths). Values that are not measured stay labeled as illustrative, as the
   skill describes (for example `meta.evidence: "illustrative"` on a waterfall without a recorded trace).
5. **Render:** `scripts/diagrams/render.sh docs/diagrams/<area>/<name>.<type>.json`. This runs
   `archify finalize <type> <source> <render> --repo-root . --quality <profile> --out-dir .archify/review/<new folder>`:
   schema and layout validation, a check of every cited path and line range at the pinned commit, delivery,
   `check --require-provenance` and the real-browser gate. On a failure, read the printed receipt, repair the
   source as the skill's delivery contract describes, and run the script again (each run gets its own review folder).
6. **Optional story:** `node .claude/skills/archify/bin/archify.mjs story draft docs/diagrams/<area>/<name>.<type>.html docs/diagrams/<area>/<name>.<type>.story.json`
   writes a brief to complete (and a `<name>.<type>.story.source.json` map of the diagram's IDs, which is gitignored);
   `scripts/diagrams/render.sh` then attaches it as `<name>.<type>.story.html`. A story video
   (`archify story video`, see the skill's `references/story-authoring.md`) is an export: write it to
   `docs/images/<area>/`.
7. **Export the images:** `node scripts/diagrams/export-images.mjs docs/diagrams/<area>/<name>.<type>.html docs/images/<area>/<name>`
   writes `<name>.png`, `<name>-dark.png`, `<name>.webp` and `<name>-dark.webp` through the viewer's own
   export. Open them and check that they read at the size the README or the docs site shows them.
8. **Add the index row** to your area's table under [Index](#index), in this form (story links only when there is
   a story):

   ```markdown
   | <What it shows> | <type> | [json](<area>/<name>.<type>.json), [story](<area>/<name>.<type>.story.json) | [html](<area>/<name>.<type>.html), [story](<area>/<name>.<type>.story.html) | [png](../images/<area>/<name>.png), [dark png](../images/<area>/<name>-dark.png), [webp](../images/<area>/<name>.webp), [dark webp](../images/<area>/<name>-dark.webp) | `<first 7 characters of the pinned SHA>` |
   ```

9. **Add it to the [gallery](gallery.md)**: a row in its area's table with the WebP preview linked to the render.
   The [documentation site](../deployment/ci-cd.md#documentation-site) build fails when a render under
   `docs/diagrams` has no link in the gallery.
10. **Verify:** `scripts/ci/verify-diagrams.sh` must pass. Commit the source, the render, the story files, the
    exports, the gallery and this README together; never commit `.archify/` or the receipts (both gitignored).

To change a diagram later, edit its source, move `meta.repository.revision` to the current `origin/master` when
the cited code changed (recheck every cited range at that commit), and repeat steps 5 to 10.

**Code Analysis reports** (`<name>-diagnosis.html`) are not rendered from a source: `archify code-analysis prepare
src/Frontend --out .archify/spa-analysis --language ts --locale en` analyzes the working tree, so run it in a clean
checkout of the commit you name in the index row. Copy `.archify/spa-analysis/analysis/repo.analysis.html` to
`docs/diagrams/<area>/<name>-diagnosis.html` (and `analysis/findings.json` and `analysis/module-graph.json` to
`<name>-diagnosis.findings.json` and `<name>-diagnosis.module-graph.json` next to it), replace the absolute paths in its "Recheck after edits" command
with the repository-relative `code-analysis prepare` command, and take the PNG export as a headless Chrome screenshot at 2x:
`"$CHROME" --headless --screenshot="$PWD/docs/images/<area>/<name>.png" --window-size=1600,1000 --force-device-scale-factor=2 "file://$PWD/docs/diagrams/<area>/<name>-diagnosis.html"`.
CI cannot regenerate these reports; it checks that each one has an index row and that its linked files exist.

### Code Analysis covers JS/TS, not C#

Archify Code Analysis supports JavaScript/TypeScript, Python, Java, Go, Rust and C/C++, but **not C#**.
It therefore runs on the React SPA only. The .NET service boundaries are enforced by **ArchUnitNET**
tests instead (see the v2 test strategy in [`docs/v2/rewrite-plan.md`](../v2/rewrite-plan.md)).

## CI: the diagrams workflow

[`.github/workflows/diagrams.yml`](../../.github/workflows/diagrams.yml) runs on pull requests and pushes to
`master` that change `docs/diagrams/**`, `docs/images/**`, `skills-lock.json` or the diagram scripts, and on manual
dispatch. It is not a required check. Its `diagrams` job:

1. installs the pinned Archify release and checks both skills against `skills-lock.json` (`scripts/ci/install-archify.sh`);
2. runs `scripts/ci/verify-diagrams.sh`: `archify doctor`; for every `<name>.<type>.json` source `validate`
   (`--repo-root .`, at the source's quality profile), `deliver` into a scratch folder, `check --require-provenance`
   and `browser-check --require-provenance` on that delivery, then a byte comparison with the committed render;
   the same comparison for an attached story; a failure for any render without a source; and the index check:
   every local link in the index tables resolves (so a missing export fails) and every source, render, story and
   diagnosis report has a row;
3. runs `scripts/ci/verify-diagrams.test.sh`, which breaks a copy of the diagrams in each of those ways (a source
   changed without a new render, a render edited by hand, a missing render, a render without a source, a missing
   export, a missing index row, a story brief changed without a new story) and expects each to fail, and checks
   that an unchanged copy and a correctly attached story pass.

Archify renders deterministically: the same source and the same Archify version give the same bytes, so the
byte comparison is what detects a source that changed without a regenerated render. The committed render carries
no provenance sidecar of its own (`*.delivery.json` records absolute paths and is gitignored); its byte identity
with the fresh delivery that passed `check --require-provenance` stands in for it. The exports are not
byte-reproducible across machines (fonts and the Chrome version change the pixels), so CI checks only that every
linked export exists; regenerate them with step 7 whenever you re-render. Run the same checks locally with
`scripts/ci/verify-diagrams.sh` and `scripts/ci/verify-diagrams.test.sh`.

## PR walkthrough diagrams (archify-pr)

The `archify-pr` skill (installed with `archify`) turns a material pull request into change-marked before/after
diagrams and an optional animated walkthrough. [CONTRIBUTING.md](../../CONTRIBUTING.md#diagrams-and-pr-walkthrough-diagrams)
says when to use it and how; nothing posts on a pull request without the author asking for it.

## Index

One table per area. Each row links the source, the render and the exports; [`verify-diagrams.sh`](../../scripts/ci/verify-diagrams.sh)
fails when a linked file is missing or a source, render, story or diagnosis report has no row. The v2 diagrams are
planned in [`docs/v2/rewrite-plan.md` section 7](../v2/rewrite-plan.md#7-archify-diagram-plan).

### architecture

The containers diagram has a guided story; it and the "after" SPA Architecture Diagnosis are indexed under
[delivery](#delivery).

| Diagram | Type | Source | Render | Export | Pinned commit |
|---|---|---|---|---|---|
| v2 system context: personas, devices, identity provider, e-mail, telemetry | architecture | [json](architecture/system-context.architecture.json) | [html](architecture/system-context.architecture.html) | [png](../images/architecture/system-context.png), [dark png](../images/architecture/system-context-dark.png), [webp](../images/architecture/system-context.webp), [dark webp](../images/architecture/system-context-dark.webp) | `d2c2c1e` |
| v2 containers (`aspire run`): SPA, BFF, six context APIs and databases, Service Bus topics | architecture | [json](architecture/containers.architecture.json) | [html](architecture/containers.architecture.html) | [png](../images/architecture/containers.png), [dark png](../images/architecture/containers-dark.png), [webp](../images/architecture/containers.webp), [dark webp](../images/architecture/containers-dark.webp) | `d2c2c1e` |
| v2 Azure deployment topology (generated Bicep, never deployed) | architecture | [json](architecture/azure-deployment.architecture.json) | [html](architecture/azure-deployment.architecture.html) | [png](../images/architecture/azure-deployment.png), [dark png](../images/architecture/azure-deployment-dark.png), [webp](../images/architecture/azure-deployment.webp), [dark webp](../images/architecture/azure-deployment-dark.webp) | `d2c2c1e` |

### runtime

| Diagram | Type | Source | Render | Export | Pinned commit |
|---|---|---|---|---|---|
| Discharge to an active care plan: intake through the BFF, one transaction for the data and the outbox, the relay and the subscribers | sequence | [json](runtime/discharge-to-care-plan.sequence.json) | [html](runtime/discharge-to-care-plan.sequence.html) | [png](../images/runtime/discharge-to-care-plan.png), [dark png](../images/runtime/discharge-to-care-plan-dark.png), [webp](../images/runtime/discharge-to-care-plan.webp), [dark webp](../images/runtime/discharge-to-care-plan-dark.webp) | `d2c2c1e` |
| Observation to dashboard: ingestion, rule evaluation, alert, task, notification, projection, live push and re-read | sequence | [json](runtime/observation-to-dashboard.sequence.json) | [html](runtime/observation-to-dashboard.sequence.html) | [png](../images/runtime/observation-to-dashboard.png), [dark png](../images/runtime/observation-to-dashboard-dark.png), [webp](../images/runtime/observation-to-dashboard.webp), [dark webp](../images/runtime/observation-to-dashboard-dark.webp) | `d2c2c1e` |
| Event choreography: every integration event from its publisher through its topic to its subscribers, with a PHI class per event | dataflow | [json](runtime/event-choreography.dataflow.json) | [html](runtime/event-choreography.dataflow.html) | [png](../images/runtime/event-choreography.png), [dark png](../images/runtime/event-choreography-dark.png), [webp](../images/runtime/event-choreography.webp), [dark webp](../images/runtime/event-choreography-dark.webp) | `d2c2c1e` |

### domain

The state machines of the five aggregates, each with the guards, the refused (409) pairs and the domain tests that
cover its transitions in its cards; one ERD per context database, from the EF Core model snapshot; and the care
coordinator's daily loop through the SPA.

| Diagram | Type | Source | Render | Export | Pinned commit |
|---|---|---|---|---|---|
| Case lifecycle (care-management) | lifecycle | [json](domain/case.lifecycle.json) | [html](domain/case.lifecycle.html) | [png](../images/domain/case.png), [dark png](../images/domain/case-dark.png), [webp](../images/domain/case.webp), [dark webp](../images/domain/case-dark.webp) | `d2c2c1e` |
| Care plan and milestone lifecycle (care-management) | lifecycle | [json](domain/care-plan.lifecycle.json) | [html](domain/care-plan.lifecycle.html) | [png](../images/domain/care-plan.png), [dark png](../images/domain/care-plan-dark.png), [webp](../images/domain/care-plan.webp), [dark webp](../images/domain/care-plan-dark.webp) | `d2c2c1e` |
| Alert lifecycle (monitoring) | lifecycle | [json](domain/alert.lifecycle.json) | [html](domain/alert.lifecycle.html) | [png](../images/domain/alert.png), [dark png](../images/domain/alert-dark.png), [webp](../images/domain/alert.webp), [dark webp](../images/domain/alert-dark.webp) | `d2c2c1e` |
| Task lifecycle (coordination) | lifecycle | [json](domain/task.lifecycle.json) | [html](domain/task.lifecycle.html) | [png](../images/domain/task.png), [dark png](../images/domain/task-dark.png), [webp](../images/domain/task.webp), [dark webp](../images/domain/task-dark.webp) | `d2c2c1e` |
| Appointment lifecycle (coordination) | lifecycle | [json](domain/appointment.lifecycle.json) | [html](domain/appointment.lifecycle.html) | [png](../images/domain/appointment.png), [dark png](../images/domain/appointment-dark.png), [webp](../images/domain/appointment.webp), [dark webp](../images/domain/appointment-dark.webp) | `d2c2c1e` |
| Care management database | erd | [json](domain/care-management.erd.json) | [html](domain/care-management.erd.html) | [png](../images/domain/care-management.png), [dark png](../images/domain/care-management-dark.png), [webp](../images/domain/care-management.webp), [dark webp](../images/domain/care-management-dark.webp) | `d2c2c1e` |
| Monitoring database | erd | [json](domain/monitoring.erd.json) | [html](domain/monitoring.erd.html) | [png](../images/domain/monitoring.png), [dark png](../images/domain/monitoring-dark.png), [webp](../images/domain/monitoring.webp), [dark webp](../images/domain/monitoring-dark.webp) | `d2c2c1e` |
| Coordination database | erd | [json](domain/coordination.erd.json) | [html](domain/coordination.erd.html) | [png](../images/domain/coordination.png), [dark png](../images/domain/coordination-dark.png), [webp](../images/domain/coordination.webp), [dark webp](../images/domain/coordination-dark.webp) | `d2c2c1e` |
| Notifications database | erd | [json](domain/notifications.erd.json) | [html](domain/notifications.erd.html) | [png](../images/domain/notifications.png), [dark png](../images/domain/notifications-dark.png), [webp](../images/domain/notifications.webp), [dark webp](../images/domain/notifications-dark.webp) | `d2c2c1e` |
| Audit database | erd | [json](domain/audit.erd.json) | [html](domain/audit.erd.html) | [png](../images/domain/audit.png), [dark png](../images/domain/audit-dark.png), [webp](../images/domain/audit.webp), [dark webp](../images/domain/audit-dark.webp) | `d2c2c1e` |
| Insights database | erd | [json](domain/insights.erd.json) | [html](domain/insights.erd.html) | [png](../images/domain/insights.png), [dark png](../images/domain/insights-dark.png), [webp](../images/domain/insights.webp), [dark webp](../images/domain/insights-dark.webp) | `d2c2c1e` |
| Coordinator daily work (Cora) | workflow | [json](domain/coordinator-daily-work.workflow.json) | [html](domain/coordinator-daily-work.workflow.html) | [png](../images/domain/coordinator-daily-work.png), [dark png](../images/domain/coordinator-daily-work-dark.png), [webp](../images/domain/coordinator-daily-work.webp), [dark webp](../images/domain/coordinator-daily-work-dark.webp) | `d2c2c1e` |

### repository

The solution at folder level: the top-level folders, the projects of `src/` and the four projects of a context.

| Diagram | Type | Source | Render | Export | Pinned commit |
|---|---|---|---|---|---|
| CareBridge solution layout | tree | [json](repository/solution.tree.json) | [html](repository/solution.tree.html) | [png](../images/repository/solution.png), [dark png](../images/repository/solution-dark.png), [webp](../images/repository/solution.webp), [dark webp](../images/repository/solution-dark.webp) | `6feed9b` |

### delivery

The rewrite from v0.6 to v2.0 on one clock, one measured trace of an abnormal reading, the guided story of the
containers diagram and the "after" SPA Architecture Diagnosis, compared with the v0.6 baseline
[below](#spa-architecture-diagnosis-before-and-after).

| Diagram | Type | Source | Render | Export | Pinned commit |
|---|---|---|---|---|---|
| Rewrite roadmap v0.6 to v2.1: legacy tag, M0 to M7 and their alpha releases, the strangler-fig cutovers, M8 released as v2.0.0 and M9 as v2.1.0 | timeline | [json](delivery/rewrite-roadmap.timeline.json) | [html](delivery/rewrite-roadmap.timeline.html) | [png](../images/delivery/rewrite-roadmap.png), [dark png](../images/delivery/rewrite-roadmap-dark.png), [webp](../images/delivery/rewrite-roadmap.webp), [dark webp](../images/delivery/rewrite-roadmap-dark.webp) | `402889e` |
| Abnormal reading to live push: one measured trace (local `aspire run`, Service Bus emulator, 2026-12-05) through monitoring, coordination, notifications, insights, audit and the SignalR pushes; raw trace in [`docs/architecture/traces`](../architecture/traces/abnormal-reading-to-live-push.trace.json) | waterfall | [json](delivery/alert-latency.waterfall.json) | [html](delivery/alert-latency.waterfall.html) | [png](../images/delivery/alert-latency.png), [dark png](../images/delivery/alert-latency-dark.png), [webp](../images/delivery/alert-latency.webp), [dark webp](../images/delivery/alert-latency-dark.webp) | `21003e1` |
| Guided story of the v2 containers: the request flow, a reading becoming an alert, the contexts reacting, the live push (about 3 minutes; the 1080p video is a [release asset](#story-video)) | architecture story | [story](architecture/containers.architecture.story.json) | [story](architecture/containers.architecture.story.html) | [poster png](../images/delivery/containers-story-poster.png) | `d2c2c1e` (the containers diagram) |
| v2 SPA Architecture Diagnosis (the "after", compared with the [v0.6 baseline](#spa-architecture-diagnosis-v06)) | code analysis | [findings](delivery/v2-spa-diagnosis.findings.json), [module graph](delivery/v2-spa-diagnosis.module-graph.json) | [html](delivery/v2-spa-diagnosis.html) | [png](../images/delivery/v2-spa-diagnosis.png) | working tree at `21003e1` (clean) |

### legacy

| Diagram | Type | Source | Render | Export | Pinned commit |
|---|---|---|---|---|---|
| v0.6 as-is architecture (the "before") | architecture | [json](legacy/v0.6-architecture.architecture.json) | [html](legacy/v0.6-architecture.architecture.html) | [png](../images/legacy/v0.6-architecture.png), [dark png](../images/legacy/v0.6-architecture-dark.png) | `0296234` |
| v0.6 SPA Architecture Diagnosis | code analysis | [findings](legacy/v0.6-spa-diagnosis.findings.json), [module graph](legacy/v0.6-spa-diagnosis.module-graph.json) | [html](legacy/v0.6-spa-diagnosis.html) | [png](../images/legacy/v0.6-spa-diagnosis.png) | working tree at `0296234` (clean) |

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
folders, generated API client, tests), and the v2 "after" diagnosis is compared with this baseline [below](#spa-architecture-diagnosis-before-and-after).
`CasesPage`, `CaseDetailPage` and `CaseTimeline` were deleted at the care-management cutover (#68);
the v2 SPA's case list and case detail pages replace them. `AlertsPage` was deleted at the monitoring
cutover (#76); the v2 SPA's alert queue and the case page's observations tab replace it. `TasksPage`
was deleted at the coordination cutover (#83); the v2 SPA's work queue (#82) replaces it. The numbers
above are the baseline at `0296234`.

## SPA Architecture Diagnosis: before and after

![Archify Code Analysis of the v2 SPA](../images/delivery/v2-spa-diagnosis.png)

The "after" report ([html](delivery/v2-spa-diagnosis.html)) is the same analysis as the [v0.6 baseline](#spa-architecture-diagnosis-v06),
run on `src/Frontend` in a clean working tree at `21003e1`:
`archify code-analysis prepare src/Frontend --out .archify/spa-analysis --language ts --locale en`. Both runs used the
same analyzer (`@archify/code-analysis 0.1.0-dev.1`), the same TypeScript adapter (`typescript@5.9.3`), the same
configuration digest and the same six rules (import cycles, module cycles, hubs, concentration, internal leaks,
function complexity; complexity is info from 15 and a warning from 25), and both leave out files the analyzer
classifies as tests or generated (110 test files in v2).

The analyzer does not classify the generated OpenAPI clients (`src/shared/api/generated`), TanStack Router's
`routeTree.gen.ts`, the Storybook stories or the per-feature API fakes as generated or test code, so the report counts
them. The "production code" column leaves them out (and the tooling scripts and configs). That split is a
classification by path made for this comparison from the same run's data, not an Archify output.

| Measure | v0.6 `src/web/carebridge-ui` (`0296234`) | v2 `src/Frontend`, whole report (`21003e1`) | v2 production code only |
|---|---|---|---|
| Files analyzed | 16 | 424 | 289 |
| Source lines | 2,455 | 48,639 | 25,394 |
| Functions | 105 | 1,577 | 952 |
| Modules (depth 2) | 8 | 15 | — |
| Resolved file-to-file dependencies | 25 | 1,239 | — |
| Findings | 6: 0 errors, 1 warning, 5 info | 28: 1 error, 7 warnings, 20 info | — |
| Findings by rule | complexity 4, concentration 1, internal leak 1 | complexity 18, internal leak 5, concentration 4, module cycle 1 | — |
| Import cycles (file level) | 0 | 0 | 0 |
| Module cycles | 0 | 1 (through `routeTree.gen.ts` and stories) | — |
| Largest module's share of lines | `src/pages` 67% (1,635 of 2,455) | `src/features` 52%, `src/shared` 41% | `src/features` 68%, in 6 context folders; the largest, monitoring, 19% |
| Strongest module edge | pages → api, 12 imports | features → shared, 408 imports | — |
| Highest function complexity | 24, `CaseDetailPage` (237 lines) | 28, `AuditApiFake.list` (a test fake) | 18, `runQueueShortcut` and `shortcutFor` (alert queue keyboard shortcuts) |
| Functions at complexity 15 or more | 4 of 105 (3.8%) | 18 of 1,577 (1.1%) | 9 of 952 (0.9%) |
| Largest hand-written file | `CaseDetailPage.tsx`, 680 lines | — | `shared/ui/sidebar.tsx`, 704 lines (shadcn/ui); next `app/live/live-updates.ts`, 325 |
| Mean file size | 153 lines | 115 lines | 88 lines |
| Case detail page | 680-line file, complexity 24, 237-line component | — | 209-line file, complexity 11, 151-line component |

What changed:

1. **The hotspot moved out of the screens.** In v0.6 the most complex function was a page component (24). In v2 the
   three complexity warnings are test and tooling code (`AuditApiFake.list` 28, `TaskApiFake.list` 25 and
   `exampleFromSchema` in `scripts/api/msw-handlers.ts` 25); in production code the highest is 18, and 0.9% of
   functions reach 15 against 3.8% before.
2. **Concentration is split by context.** `src/features` holds 68% of the production lines, the same share
   `src/pages` had, but in six bounded-context folders (monitoring 19%, coordination 15%, care-management 14%,
   insights 10%, audit 6%, notifications 3%), each with its own `api/` hooks over the generated client. Two of the
   four concentration warnings are generated clients over 1,500 lines (`coordination.ts` 2,883, `monitoring.ts` 2,184).
3. **Layering replaced direct calls.** v0.6 pages called the hand-written `api/client.ts` directly (pages → api, 12
   imports). In v2 features go through `src/shared` (408 imports), and only `routes` and `app` import from features.
4. **One module cycle, no file cycles (error).** `src → src/app → src` through six modules: `main.tsx` imports
   `app/App.tsx`, `app/router.tsx` imports the generated `routeTree.gen.ts`, which imports `routes/*`, and
   `routes/__root.tsx` imports `app/router.tsx` for a type. Stories close two more loops (`shared/tour` stories import
   `app/demo/tour-steps.ts`; `.storybook` and `shared` import each other). It is a package-level loop created by the
   router's generated file, not a runtime import cycle.
5. **Internal leaks (5 info).** `src/shared` has no barrel file: 44 of its 126 files are imported directly (the
   shadcn/ui and `shared/api` style). `src/app`, `src/features` and `.storybook` have no entry file either.

The SPA grew about tenfold in production lines (2,455 to 25,394) while the mean file shrank from 153 to 88 lines.
As for the baseline, these are static maintenance signals, not proof of defects.

## Story video

The guided story of the containers diagram
([story html](architecture/containers.architecture.story.html), [brief](architecture/containers.architecture.story.json))
walks through the request flow, an abnormal reading becoming an alert, the contexts reacting on their own
subscriptions and the SignalR push, in about 3 minutes. Open the story HTML and press Play, or export it from its
Export menu (1080p WebM or MP4).

[![Poster frame of the CareBridge v2 story video](../images/delivery/containers-story-poster.png)](architecture/containers.architecture.story.html)

The 1080p video export is too large for git; it is attached to the v2.0.0 GitHub release instead. To export it
again, run `scripts/diagrams/render.sh docs/diagrams/architecture/containers.architecture.json` and use the story
page's Export menu, or call `Archify.story.exportVideo({ format: "mp4" })` in its page. The export carries a
background music track and the release asset has none: drop the track before uploading, without re-encoding the
video, with `ffmpeg -i in.mp4 -map 0:v -c:v copy -an -movflags +faststart carebridge-v2-story.mp4`.
