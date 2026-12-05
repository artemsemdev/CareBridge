# ADR-021: Documentation Site with Zensical on GitHub Pages

**Status:** Accepted
**Date:** 2026-12-05
**Deciders:** Solution architect
**Related:** [#108](https://github.com/artemsemdev/CareBridge/issues/108), [#106](https://github.com/artemsemdev/CareBridge/issues/106) (the docs it publishes), [ADR-015](015-technology-stack-and-version-policy.md) (version policy), [CI/CD: documentation site](../deployment/ci-cd.md#documentation-site), [diagram gallery](../diagrams/gallery.md)

## Context

The documentation in `docs/` is written for GitHub: about 90 Markdown pages that link to each other and to GitHub's
heading anchors, about 300 relative links to files outside `docs/` (source code, workflows, the root README), mermaid
code blocks, raw HTML, PNG exports of the diagrams and the interactive Archify diagrams, which are self-contained HTML
pages in `docs/diagrams`. `scripts/docs/check-links.py` checks every relative link and anchor offline. A browsable
site makes the docs and the interactive diagrams easier to share than the repository view (#108).

What the site needs: it reads `docs/` where it is, without moving or copying the Markdown in the repository; it
renders the mermaid blocks; it has search, a light and a dark theme and navigation by section; its build fails on a
broken internal link or anchor; its tools are pinned with hashes; it is built and deployed by GitHub Actions on the
free tier, with no hosted service.

The candidates, as of December 2026:

- **Material for MkDocs** (9.x) on **MkDocs 1.6**. The usual choice until now, and it would read `docs/` as it is.
  But its maintainers put it in maintenance mode in November 2025, when they started Zensical: feature development
  ended, and critical bug and security fixes continue until 5 May 2027. MkDocs itself has had no release since 1.6.1
  (August 2024), its maintainers describe it as unmaintained, and MkDocs 2.0 drops plugins and is incompatible with
  Material's theme. Choosing it now means choosing a stack with a known end date.
- **Zensical** (0.1.x, MIT). The successor that Material's team builds: the same theme and features (navigation tabs,
  search, palette toggle, mermaid, code copy), configured in `zensical.toml` or in an `mkdocs.yml` it reads natively.
  It validates internal links and anchors at build time and aborts in strict mode. It is young: 0.1.0 shipped on
  5 November 2026, and its replacement for MkDocs plugins (a module system) is not finished, so it has no build hooks
  yet. It renders with Python-Markdown, like MkDocs.
- **Astro Starlight**. It renders GitHub-flavored Markdown natively and has good search. But it wants its content in a
  content collection whose schema requires a `title` front matter on every page (none of the pages has one), relative
  `.md` links and mermaid each need a remark plugin, and the site would be an Astro project with its own Node
  dependencies. That is the most glue for this repository.

## Decision

**Build the site with Zensical and deploy it to GitHub Pages** with the workflow `docs-site.yml`, at
<https://artemsemdev.github.io/CareBridge/>.

1. **Configuration:** `zensical.toml` at the repository root holds the site's name and URL, the navigation (Overview,
   Product, Architecture, Decisions, Diagrams, Security, Operations, Developer, Testing, and Archive (v0.6) last), the
   theme (tabs, section index pages, search, a light, a dark and an automatic palette, system fonts) and the Markdown
   extensions. Every page of `docs/` must be in the navigation.
2. **`docs/` stays the source.** `scripts/docs/build-site.py` copies the files of `docs/` that git knows to
   `artifacts/docs-site/docs` (gitignored) and runs `zensical build --strict` on that copy. The copy differs only in
   its links: a link to a file or folder outside `docs/` points at that file on GitHub, at the commit being built; a
   link to a folder of `docs/` points at its README (the folder's index page on the site); a page's link to itself
   becomes a link to its own anchor. A Zensical module could do this inside the build once modules exist; until then
   the copy is the only place, because Zensical validates links in the Markdown source. Paths stay the same, so
   Zensical's messages name the file under `docs/`.
3. **Strict on links, twice.** Before Zensical runs, the script runs the checks of `check-links.py` on `docs/` (every
   relative link, image and anchor, as GitHub resolves them), checks that every page is in the navigation and that
   every Archify render is linked from the [gallery](../diagrams/gallery.md). Zensical then fails on a link to a
   missing page or anchor of the site.
4. **The Markdown renders as on GitHub.** Heading anchors use `pymdownx.slugs.slugify` (lower case), which produces
   GitHub's anchors for the headings the docs link to. Two shims cover the places where Python-Markdown differs from
   GitHub: `mdx_truly_sane_lists` (nested lists indented by two or three spaces) and `scripts/docs/github_lists.py`
   (a list that starts right after a paragraph line).
5. **The Archify diagrams are static pages.** They are self-contained, so the site serves them as they are, under
   `/CareBridge/diagrams/`; they work from that sub-path. The gallery shows a preview of each, linked to its page, and
   embeds the system context in an `iframe`.
6. **Pinned tools.** `scripts/docs/requirements.in` lists Zensical and `mdx-truly-sane-lists`;
   `scripts/docs/requirements.txt` pins them and every transitive package by version and sha256 (pip-compile), and
   the workflow installs with `--require-hashes`. Dependabot (pip) proposes updates after its 7-day cooldown, and the
   pull request builds the site.
7. **The workflow:** pull requests that change `docs/**`, `zensical.toml`, `scripts/docs/**` or the workflow build
   the site and never deploy; a push to `master` with those changes, or a manual dispatch on `master`, builds and
   deploys it. The build job has `contents: read`; the deploy job has `pages: write` and `id-token: write` and runs in
   the `github-pages` environment. Actions are pinned to commit SHAs. No schedule.

## Consequences

- One `docs/` serves both readers: GitHub renders the files, the site renders the same files with search, tabs and a
  theme toggle. Nothing is duplicated in the repository.
- Zensical is pre-1.0: a minor release may change its configuration or output. The pull request that updates it
  builds the site in strict mode, which catches a breaking change before it deploys.
- The glue is small but real: the staging script (with a self-test in CI) and the two list shims. When Zensical's
  modules can rewrite links, the staging step can go.
- Links from the site into the code point at the commit the site was built from, so they match the docs. The site is
  rebuilt only when the docs, its configuration or its scripts change.
- The pages load mermaid at run time from unpkg (`mermaid@11`, the theme's default) to draw the mermaid blocks; that
  is the site's only third-party request besides GitHub's API for the repository's star count. Search runs in the
  browser on an index built with the site.
- The PNG exports in the pages are the light ones in both palettes. An embedded Archify diagram follows the
  operating system's light or dark preference, not the site's toggle.
- GitHub Pages must be enabled with "GitHub Actions" as its source; until then the deploy job fails at
  `configure-pages` and the build job still checks every pull request.

## Alternatives Considered

### Material for MkDocs

Rejected. It would render the same pages with less work today (MkDocs hooks can rewrite links during the build), but
the theme is in maintenance mode with fixes until May 2027 and MkDocs 1.x is unmaintained. Zensical keeps the same
theme and Markdown with an active upstream; moving back would mean converting `zensical.toml` to `mkdocs.yml`.

### Astro Starlight

Rejected. Native GFM rendering would remove the list shims, but front matter on every page (or a custom content
loader), link-rewriting and mermaid plugins, and a separate Node project are more glue than the staging step.

### GitHub's own rendering only

Rejected. The repository view has no search across pages, no navigation between sections and does not serve the
Archify HTML pages as pages: GitHub shows their source.
