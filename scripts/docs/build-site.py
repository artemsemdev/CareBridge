#!/usr/bin/env python3
"""Builds the documentation site from docs/ with Zensical (#108, ADR-021).

    python3 scripts/docs/build-site.py               # stage docs/ and build the site in strict mode
    python3 scripts/docs/build-site.py --serve       # stage docs/ and serve it at http://localhost:8000/CareBridge/
    python3 scripts/docs/build-site.py --self-test

Run it with the Python that has the pinned tools installed (scripts/docs/requirements.txt, see
docs/deployment/ci-cd.md "Documentation site"). The Markdown stays where it is: the script copies the files of docs/
that git tracks (or would add) to artifacts/docs-site/docs, rewrites the links that only work on GitHub, and runs
Zensical on that copy with zensical.toml. The copy keeps every path, so Zensical's messages name the file under docs/.

The rewrites, outside fenced code, inline code and HTML comments:

- a relative link to a file or folder outside docs/ (source code, workflows, the root README) points at that file on
  GitHub, at the commit being built, because the site holds only docs/;
- a relative link to a folder of docs/ points at the folder's README.md, its index page on the site, or at the folder
  on GitHub when it has none; a link to a dotfile of docs/ (not published) points at GitHub too;
- a link of a page to itself becomes a link to its own anchor (Zensical leaves `README.md` unresolved on README.md).

Before Zensical runs, every relative link and anchor of docs/ must resolve (scripts/docs/check-links.py, which also
covers images and the Archify HTML pages), every page must be in the navigation of zensical.toml, and every Archify
render under docs/diagrams must be linked from the gallery (docs/diagrams/gallery.md). Zensical then fails the build
(strict) on a link to a missing page or anchor. Exit codes: 0 on success, 1 when a check or the build fails.
"""

from __future__ import annotations

import argparse
import importlib.util
import os
import re
import shutil
import subprocess
import sys
import tomllib
from pathlib import Path
from urllib.parse import quote, unquote

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parents[1]
CONFIG = REPO_ROOT / "zensical.toml"
DOCS = "docs"
GALLERY = "docs/diagrams/gallery.md"


def _load_link_checker():
    spec = importlib.util.spec_from_file_location("check_links", HERE / "check-links.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


links = _load_link_checker()


def _mask(text: str, pattern: re.Pattern[str]) -> str:
    """Replaces each match with spaces (newlines kept), so positions in the text stay the same."""
    return pattern.sub(lambda match: re.sub(r"[^\n]", " ", match.group(0)), text)


def link_spans(line: str) -> list[tuple[int, int]]:
    """Returns the (start, end) of each link target in a line of prose: inline links and images, reference
    definitions and href/src attributes, not those inside inline code."""
    masked = _mask(line, links.INLINE_CODE)
    spans: dict[int, int] = {}
    for match in links.INLINE_LINK.finditer(masked):
        spans[match.start(1)] = match.end(1)
    definition = links.REFERENCE_DEFINITION.match(masked)
    if definition:
        spans[definition.start(1)] = definition.end(1)
    for match in links.HTML_ATTRIBUTE.finditer(masked):
        group = 1 if match.group(1) is not None else 2
        spans[match.start(group)] = match.end(group)
    return sorted(spans.items())


def rewrite_target(target: str, source: str, paths: set[str], repository: str, ref: str) -> str:
    """Returns the target a link of the Markdown file `source` (repository-relative) gets on the site."""
    bracketed = target.startswith("<") and target.endswith(">")
    bare = target[1:-1] if bracketed else target
    if not bare or links.SCHEME.match(bare) or bare.startswith("#"):
        return target
    location, hashmark, fragment = bare.partition("#")
    location, question, query = location.partition("?")
    if location.startswith("/"):
        key = links._normalize(REPO_ROOT / unquote(location).lstrip("/"))
    else:
        key = links._normalize(REPO_ROOT / Path(source).parent / unquote(location))
    if key is None or key not in paths:
        return target  # check-links.py reports it
    is_folder = key == "" or any(name.startswith(key + "/") for name in paths)
    suffix = (question + query) + (hashmark + fragment)
    published = not any(part.startswith(".") for part in key.split("/"))  # Zensical skips dotfiles
    if (key == DOCS or key.startswith(DOCS + "/")) and published:
        rewritten = target
        if is_folder and f"{key}/README.md" in paths:
            key, is_folder = f"{key}/README.md", False
            rewritten = _wrap(location.rstrip("/") + "/README.md" + suffix, bracketed)
        if key == source:
            # A page's link to itself: Zensical leaves "README.md" unresolved on a README.md page (its index.html).
            return _wrap("#" + fragment, bracketed)
        if not is_folder:
            return rewritten
    kind = "tree" if is_folder else "blob"
    url = f"{repository}/{kind}/{ref}" + (f"/{quote(key)}" if key else "")
    return _wrap(url + suffix, bracketed)


def _wrap(target: str, bracketed: bool) -> str:
    return f"<{target}>" if bracketed else target


def rewrite_markdown(text: str, source: str, paths: set[str], repository: str, ref: str) -> str:
    """Returns the Markdown with every link target rewritten for the site (see the module docstring)."""
    prose = {number for number, _ in links.markdown_lines(text)}
    masked = _mask(text, links.HTML_COMMENT)
    original_lines = text.split("\n")
    masked_lines = masked.split("\n")
    for index, masked_line in enumerate(masked_lines):
        if index + 1 not in prose:
            continue
        line = original_lines[index]
        for start, end in reversed(link_spans(masked_line)):
            line = line[:start] + rewrite_target(line[start:end], source, paths, repository, ref) + line[end:]
        original_lines[index] = line
    return "\n".join(original_lines)


def nav_pages(items) -> set[str]:
    """Returns every page named in a Zensical navigation."""
    pages: set[str] = set()
    for item in items if isinstance(items, list) else [items]:
        if isinstance(item, str):
            pages.add(item)
        elif isinstance(item, dict):
            for value in item.values():
                pages |= nav_pages(value)
    return pages


def stage(config: dict, paths: set[str], ref: str) -> tuple[Path, list[str]]:
    """Copies docs/ into the staging folder with rewritten links; returns the folder and the problems found."""
    project = config["project"]
    staged = REPO_ROOT / project["docs_dir"]
    if staged.exists():
        shutil.rmtree(staged)
    repository = project["repo_url"].rstrip("/")
    pages: list[str] = []
    for name in sorted(paths):
        if not name.startswith(DOCS + "/") or not (REPO_ROOT / name).is_file():
            continue
        relative = name[len(DOCS) + 1:]
        destination = staged / relative
        destination.parent.mkdir(parents=True, exist_ok=True)
        if name.endswith(".md"):
            pages.append(relative)
            text = (REPO_ROOT / name).read_text(encoding="utf-8")
            destination.write_text(rewrite_markdown(text, name, paths, repository, ref), encoding="utf-8")
        else:
            shutil.copy2(REPO_ROOT / name, destination)
    missing = sorted(set(pages) - nav_pages(project.get("nav", [])))
    problems = [f"{DOCS}/{page}: not in the navigation (nav in zensical.toml)" for page in missing]
    unknown = sorted(page for page in nav_pages(project.get("nav", [])) if page not in pages)
    problems += [f"zensical.toml: nav names {page}, which is not a page of {DOCS}/" for page in unknown]
    gallery = (REPO_ROOT / GALLERY).read_text(encoding="utf-8")
    renders = sorted(name for name in paths if name.startswith(DOCS + "/diagrams/") and name.endswith(".html"))
    for render in renders:
        if f"({Path(render).relative_to(Path(GALLERY).parent).as_posix()})" not in gallery:
            problems.append(f"{render}: no link in {GALLERY}, so the site does not show it")
    return staged, problems


def self_test() -> int:
    paths = {"", "docs", "docs/a", "docs/a/README.md", "docs/a/b.md", "docs/c", "docs/c/x.png", "src", "src/App.cs",
             "README.md"}
    repository, ref = "https://github.com/o/r", "abc123"
    cases = {
        "[x](README.md)": "[x](README.md)",
        "[x](b.md)": "[x](#)",
        "[x](README.md#y)": "[x](README.md#y)",
        "[x](../../src/App.cs#L3)": "[x](https://github.com/o/r/blob/abc123/src/App.cs#L3)",
        "[x](../../src/)": "[x](https://github.com/o/r/tree/abc123/src)",
        "[x](../../README.md)": "[x](https://github.com/o/r/blob/abc123/README.md)",
        "[x](../c/)": "[x](https://github.com/o/r/tree/abc123/docs/c)",
        "[x](./)": "[x](./README.md)",
        "[x](../a)": "[x](../a/README.md)",
        "[x](https://example.org/a.md)": "[x](https://example.org/a.md)",
        "`[x](../../src/App.cs)`": "`[x](../../src/App.cs)`",
        "<a href=\"../../src/App.cs\">x</a>": "<a href=\"https://github.com/o/r/blob/abc123/src/App.cs\">x</a>",
        "[ref]: ../../src/App.cs": "[ref]: https://github.com/o/r/blob/abc123/src/App.cs",
        "<!-- [x](../../src/App.cs) --> [y](../../src/App.cs)":
            "<!-- [x](../../src/App.cs) --> [y](https://github.com/o/r/blob/abc123/src/App.cs)",
        "```\n[x](../../src/App.cs)\n```": "```\n[x](../../src/App.cs)\n```",
        "[x](missing.md)": "[x](missing.md)",
        "[x](b.md#top)": "[x](#top)",
        "[x](.hidden)": "[x](https://github.com/o/r/blob/abc123/docs/a/.hidden)",
    }
    paths |= {"docs/a/.hidden"}
    failures = []
    for text, expected in cases.items():
        actual = rewrite_markdown(text, "docs/a/b.md", paths, repository, ref)
        if actual != expected:
            failures.append(f"{text!r}: expected {expected!r}, got {actual!r}")
    nav = [{"Home": "README.md"}, {"Section": ["a/README.md", {"B": "a/b.md"}]}]
    if nav_pages(nav) != {"README.md", "a/README.md", "a/b.md"}:
        failures.append(f"nav_pages: got {nav_pages(nav)}")
    sys.path.insert(0, str(HERE))
    from github_lists import GitHubListsPreprocessor  # needs Markdown: run the self-test with the site's tools
    list_cases = {
        "Legend:\n- a\n- b": "Legend:\n\n- a\n- b",
        "Text\n1. one\n2. two": "Text\n\n1. one\n2. two",
        "Year\n2026. was good": "Year\n2026. was good",
        "- a\n  lazy\n- b": "- a\n  lazy\n- b",
        "1. x\n   - y": "1. x\n   - y",
        "```\nkey:\n- a\n```": "```\nkey:\n- a\n```",
    }
    for text, expected in list_cases.items():
        actual = "\n".join(GitHubListsPreprocessor(None).run(text.split("\n")))
        if actual != expected:
            failures.append(f"github_lists {text!r}: expected {expected!r}, got {actual!r}")
    for failure in failures:
        print(f"self-test failed: {failure}", file=sys.stderr)
    print("self-test passed" if not failures else f"{len(failures)} self-test failure(s)")
    return 1 if failures else 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--serve", action="store_true", help="serve the staged site instead of building it")
    parser.add_argument("--self-test", action="store_true", help="test the link rewriting and github_lists, then exit")
    arguments = parser.parse_args()
    if arguments.self_test:
        return self_test()

    config = tomllib.loads(CONFIG.read_text(encoding="utf-8"))
    paths = links.known_paths()
    docs_files = links.markdown_files([str(REPO_ROOT / DOCS)], paths)
    problems = links.check(docs_files, paths)
    ref = subprocess.run(["git", "-C", str(REPO_ROOT), "rev-parse", "HEAD"], check=True, capture_output=True,
                         text=True).stdout.strip()
    staged, nav_problems = stage(config, paths, ref)
    problems += nav_problems
    for problem in problems:
        print(problem, file=sys.stderr)
    if problems:
        print(f"{len(problems)} problem(s): fix them before the site can build.", file=sys.stderr)
        return 1
    print(f"Staged {len(docs_files)} pages of {DOCS}/ in {staged.relative_to(REPO_ROOT)} (links to the repository at "
          f"{ref[:12]}).", file=sys.stderr)

    command = [sys.executable, "-m", "zensical", "serve" if arguments.serve else "build", "--config-file", str(CONFIG)]
    if not arguments.serve:
        command += ["--clean", "--strict"]
    # The site's own Markdown extension (github_lists.py) is imported from this folder.
    python_path = os.pathsep.join(filter(None, [str(HERE), os.environ.get("PYTHONPATH")]))
    return subprocess.run(command, cwd=REPO_ROOT, env={**os.environ, "PYTHONPATH": python_path}).returncode


if __name__ == "__main__":
    sys.exit(main())
