# Releasing

**Document type:** Developer guide
**Last updated:** 2026-12-02

Every v2 milestone ends with a GitHub release: `v2.0.0-alpha.N` pre-releases for M1 to M6, `-beta.N` for M7, and
`-rc.N` and then `v2.0.0` for M8 ([rewrite plan](../v2/rewrite-plan.md), [#46](https://github.com/artemsemdev/CareBridge/issues/46)).
[release-please](https://github.com/googleapis/release-please) computes the version and writes
[`CHANGELOG.md`](../../CHANGELOG.md) from the Conventional Commit subjects on `master`. The maintainer runs it with
[`scripts/release.sh`](../../scripts/release.sh); no workflow cuts releases.

## At a glance

```mermaid
graph LR
    A[squash merges on master] --> B["release.sh release-pr"]
    B --> C[release pull request: version + CHANGELOG entry]
    C -->|CI green, squash merge| D["release.sh github-release"]
    D --> E[tag + draft release]
    E --> F[notes + Known limitations, published as pre-release]
```

| Step | Command | Changes on GitHub |
|---|---|---|
| Preview the next version and changelog entry | `scripts/release.sh release-pr --dry-run` | None |
| Open or update the release pull request | `scripts/release.sh release-pr` | Branch `release-please--branches--master`, one commit, the pull request and its `autorelease: pending` label |
| Preview the release | `scripts/release.sh github-release --dry-run` | None |
| Tag and publish the release | `scripts/release.sh github-release --title "<milestone>"` | Tag `v<version>`, the GitHub release, a comment and the `autorelease: tagged` label on the release pull request |

`--dry-run` only reads from GitHub: release-please's dry run builds the pull request or the release in memory and
prints it, and the script's own steps skip every write. Without `--dry-run`, the script shows the GitHub login it
acts as and asks before it writes anything (`--yes` skips the question).

## Why the maintainer runs releases

The repository's policy is that commits, pull requests, tags and releases are authored by the maintainer; the only
automated authors are Dependabot's dependency updates. release-please usually runs in GitHub Actions with the
workflow token, which would author the release pull request, its commit and the release as `github-actions[bot]`.
Running the same tool locally with the maintainer's GitHub CLI login keeps the authorship consistent. A side effect:
pull requests opened with a personal token trigger the normal CI workflows, which pull requests opened with the
workflow token do not.

CI still checks everything that feeds a release, without write permissions: the pull request title and the
release-please configuration ([CI checks](#ci-checks)).

## Version scheme

| Milestone | Versions | How the version is set |
|---|---|---|
| M1 · Platform Foundation | `v2.0.0-alpha.1` | `initial-version` in [`release-please-config.json`](../../release-please-config.json), used once because no release exists yet |
| M2 to M6 | `v2.0.0-alpha.2` to `v2.0.0-alpha.6` | Automatic: every release bumps the pre-release number |
| M7 · Production Hardening | `v2.0.0-beta.1`, `-beta.2`, … | A `Release-As: 2.0.0-beta.1` footer once, then automatic ([switching](#switching-to-beta-rc-and-200)) |
| M8 · Portfolio Launch | `v2.0.0-rc.1`, …, then `v2.0.0` | `Release-As: 2.0.0-rc.1`, then `Release-As: 2.0.0` and the switch to normal versioning |

The milestone-to-number mapping above assumes one release per milestone. An extra release in between, for example
a fix, simply takes the next number; the milestone is in the release title (`--title`), not in the version.

The configuration uses release-please's `prerelease` versioning: while the version has a pre-release part, every
release only increments its last number, whatever the commit types (`feat`, `fix` and breaking changes alike). So
`2.0.0-alpha.3` is always followed by `2.0.0-alpha.4`, and nothing moves to `beta`, `rc` or `2.0.0` without an
explicit `Release-As`. `prerelease: true` makes the GitHub release a pre-release for every `-alpha`, `-beta` and
`-rc` version; `2.0.0` is published as a normal release and marked as the latest.

Tags are `v<version>`. The archived `v0.6-legacy` tag is not a semantic version, so release-please ignores it.

## How the changelog is built

- **Input.** The subjects of the squash commits on `master`, which are the pull request titles. That is why the
  [`pr-title`](#ci-checks) check exists. Commit bodies only add issue references (`Closes #41` is rendered as
  `refs #41`, so merging a release pull request closes no issue) and breaking-change notes.
- **Start.** The first release collects the commits after `bootstrap-sha`, the commit tagged `v0.6-legacy`, so the
  changelog starts with the v2 program and not with the whole history. Later releases start at the previous release.
- **Sections.** Keep a Changelog headings, mapped from the commit type in `changelog-sections`:

  | Commit type | Section |
  |---|---|
  | `feat` | Added |
  | `perf`, `refactor`, `revert` | Changed |
  | `fix` | Fixed |
  | `security` | Security |
  | `docs` | Documentation |
  | `build`, `ci`, `test` | Build, CI and tests (includes Dependabot updates) |
  | `style`, `chore` | Not listed |

  A breaking change (`!` or a `BREAKING CHANGE:` footer) is also listed under **⚠ BREAKING CHANGES**. Keep a
  Changelog's Deprecated and Removed have no commit type of their own; describe them in the subject of a `feat`,
  `refactor` or breaking change.
- **Output.** The release pull request prepends the entry to `CHANGELOG.md`, below its introduction and above the
  `0.6-legacy` link, and the same entry becomes the start of the release notes. Never edit generated entries; fix
  the source instead (see [Troubleshooting](#troubleshooting)).

## Release notes and Known limitations

A GitHub release has two parts:

1. the changelog entry that release-please generates;
2. [`.github/release-notes-template.md`](../../.github/release-notes-template.md), appended by
   `scripts/release.sh github-release`: **Known limitations** and links to the changelog and the roadmap.

The template is versioned like code. Before each release, update its Known limitations for the milestone in a normal
pull request (for example `chore(release): update known limitations for 2.0.0-alpha.1`), and set the marker line to
the version being released:

```html
<!-- reviewed-for: 2.0.0-alpha.1 -->
```

`github-release` reads the template from `master` and refuses to publish a version that does not match
`reviewed-for`, so stale limitations cannot ship by accident. Lines that hold only an HTML comment are dropped,
`{{version}}` and `{{tag}}` are filled in, and the result is appended to the draft release before it is published.
Keep each bullet on one line: GitHub renders every line break in release notes. The test strategy's pre-release gate
also requires the notes to list known limitations ([test strategy §4.1](../testing/test-strategy.md#41-gates)).

## Cutting a milestone release

Prerequisites: push access to the repository, the GitHub CLI logged in as yourself (`gh auth status`), and
Node.js 22 or later. release-please runs through `npx` at the version pinned in `scripts/release.sh`, so nothing is
installed in the repository.

1. **Gate.** Check the milestone's exit criteria and the pre-release gate of the
   [test strategy §4.1](../testing/test-strategy.md#41-gates), as far as its stages exist at that milestone. CI on
   `master` is green.
2. **Preview.** `scripts/release.sh release-pr --dry-run` prints the version and the changelog entry that the
   release pull request would get.
3. **Known limitations.** Update `.github/release-notes-template.md` and its `reviewed-for` marker in a pull request
   and merge it.
4. **Release pull request.** `scripts/release.sh release-pr` opens it, or updates it to the current `master`. Run it
   again after every later merge that should be part of the release. Do not edit the pull request by hand: the next
   run overwrites it.
5. **Merge.** Review the version and the changelog entry, wait for the required checks, and squash merge. Keep the
   title (`chore(master): release <version>`); release-please finds the merged pull request by its title and its
   `autorelease: pending` label.
6. **Publish.** `scripts/release.sh github-release --dry-run`, then
   `scripts/release.sh github-release --title "<milestone name>"`. It tags the merge commit, lets release-please
   create a draft release, appends the template and publishes the release.
7. **Check.** Open the release page: version, pre-release flag, notes and Known limitations. Update
   [ROADMAP.md](../../ROADMAP.md) when the milestone closes.

Run `github-release` before the next `release-pr`: release-please opens no new release pull request while a merged
one is still untagged.

### Example: `v2.0.0-alpha.1` at the end of M1

```bash
git switch master && git pull --ff-only
scripts/release.sh release-pr --dry-run          # expect: title: chore(master): release 2.0.0-alpha.1

# Known limitations for M1, reviewed-for: 2.0.0-alpha.1 (normal pull request)
git switch -c chore/46-known-limitations-alpha-1
"${EDITOR:-vi}" .github/release-notes-template.md
git commit -am "chore(release): update known limitations for 2.0.0-alpha.1"
git push -u origin HEAD
gh pr create --fill
# ...required checks green, then squash merge on GitHub

scripts/release.sh release-pr                    # opens "chore(master): release 2.0.0-alpha.1"
# ...review the pull request, required checks green, then squash merge on GitHub

scripts/release.sh github-release --dry-run
scripts/release.sh github-release --title "Platform Foundation"
```

## Switching to beta, rc and 2.0.0

`Release-As: <version>` is a commit footer that sets the next version once. The repository squash merges with the
pull request title as the subject and the pull request body as the message, so put the footer on the last line of the
body of the pull request that starts the new phase (or pass it in `gh pr merge --body`):

```text
chore(release): start the beta phase

Release-As: 2.0.0-beta.1
```

- **Beta (M7).** Also set `"prerelease-type": "beta"` in the package entry of `release-please-config.json` in the
  same pull request (it only takes effect where a version has no pre-release part, but it documents the phase).
  After `2.0.0-beta.1` is released, the next releases are `-beta.2`, `-beta.3`, … automatically.
- **Release candidates (M8).** The same with `Release-As: 2.0.0-rc.1` and `"prerelease-type": "rc"`.
- **2.0.0 (M8).** `Release-As: 2.0.0`, and in the same pull request set `"versioning": "default"` and
  `"prerelease": false` and remove `initial-version`. Left on `prerelease` versioning, the release after `2.0.0`
  would become `2.1.0-alpha`.

Run `scripts/release.sh release-pr --dry-run` after the merge to check that the release pull request shows the new
version. To try the configuration change before merging it, preview the branch:
`scripts/release.sh release-pr --dry-run --preview-ref <branch>` (a footer in an unmerged branch commit counts too).

## CI checks

| Check | Workflow | What it proves |
|---|---|---|
| `pr-title` | [`pr-title.yml`](../../.github/workflows/pr-title.yml), on `opened`, `edited`, `synchronize` and `reopened` | The title is a Conventional Commit of at most 92 characters, so the squash subject stays within 100 with ` (#NNNN)`. Runs [`scripts/check-commit-msg.sh --pr-title`](../../scripts/check-commit-msg.sh); Dependabot titles get the 100-character commit limit. |
| `release-config` | [`ci.yml`](../../.github/workflows/ci.yml), every pull request and push to `master` | `release-please-config.json` and `.release-please-manifest.json` match the JSON schemas shipped with the pinned release-please, the `$schema` URL names the pinned version, and a release-please dry run succeeds. The job summary shows the preview: version and changelog entry. |

Both use the read-only token. `release-config` runs `scripts/release.sh release-pr --dry-run --preview-ref HEAD`: in
a throwaway clone where the checked-out commit stands in for `master`. On a pull request that is the merge commit, so
the preview lists the branch's individual commits; after the squash merge they become one entry.

## Upgrading release-please

1. Change `release_please_version` in `scripts/release.sh` and the version in the `$schema` URL of
   `release-please-config.json`; the `release-config` job fails when they differ.
2. Read the release notes of the versions in between, especially for the `prerelease` versioning strategy, the
   changelog format and the CLI options the script uses (`--local`, `--dry-run`, `--config-file`, `--manifest-file`).
3. Check the preview in the `release-config` job summary of the upgrade pull request.

Dependabot does not track a version that is only used through `npx`; check for updates when a milestone closes.

## Troubleshooting

| Symptom | Fix |
|---|---|
| A changelog line is wrong or missing | The squash subject is the source. For an open pull request, fix its title. For a merged one, add a `BEGIN_COMMIT_OVERRIDE` … `END_COMMIT_OVERRIDE` block with the corrected Conventional Commit message to the body of that merged pull request ([release-please docs](https://github.com/googleapis/release-please#how-can-i-fix-release-notes)) and rerun `release-pr`. The `--preview-ref` dry run reads only commit messages, so it does not show overrides. |
| `release-pr` reports no user-facing commits | Only `style` or `chore` commits since the last release. Nothing to release. |
| `release-pr` aborts: untagged, merged release pull requests outstanding | Run `scripts/release.sh github-release` first. |
| `github-release` refuses: reviewed for another version | Update the Known limitations and the `reviewed-for` marker on `master`, then rerun. Nothing was created yet. |
| `github-release` stopped after the draft was created | Rerun it: it finds the draft release, appends the notes and publishes it. |
| The release must be withdrawn | `gh release delete v<version> --cleanup-tag`, then fix the cause; the next `github-release` recreates it from the merged release pull request only if that pull request is labeled `autorelease: pending` again. |
| The wrong version is proposed | Add a `Release-As: <version>` footer ([switching](#switching-to-beta-rc-and-200)). |
