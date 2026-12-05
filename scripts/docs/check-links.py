#!/usr/bin/env python3
"""Checks the relative links and anchors of every Markdown file in the repository, offline (#106).

    python3 scripts/docs/check-links.py               # every Markdown file git knows about
    python3 scripts/docs/check-links.py docs README.md  # only these files or folders
    python3 scripts/docs/check-links.py --self-test

For each Markdown file that git tracks (or that is new and not ignored), it reads the inline links and images
(`[text](target)`, `![alt](target)`, and an image inside a link's text, `[![alt](image)](target)`, both targets), the
reference definitions (`[id]: target`) and the `href`/`src` attributes of
inline HTML, outside fenced code blocks, inline code and HTML comments. A relative target must name a file or folder
that git tracks or that is new and not ignored, so a link to a build output that exists only on one machine fails
here as it would on GitHub. A `#fragment` on a Markdown target (or on the file itself) must name a heading anchor as
GitHub renders it, or an explicit `id`/`name` attribute. Fragments on other files (`#L12` line anchors, HTML pages)
are not checked. A file of the context template (templates/carebridge-context/) is checked from where `dotnet new`
writes it, and from where it is.

External URLs (any target with a scheme: https:, mailto:, ...) are never fetched: the check is offline, so it cannot
fail because a website is down. Uses only the Python standard library. Exit codes: 0 when every link resolves, 1
otherwise; each broken link is printed as `file:line: target: reason`.
"""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
import tempfile
import unicodedata
from pathlib import Path
from urllib.parse import unquote

REPO_ROOT = Path(__file__).resolve().parents[2]
TEMPLATE_ROOT = "templates/carebridge-context"

FENCE = re.compile(r"^\s{0,3}(`{3,}|~{3,})")
ATX_HEADING = re.compile(r"^\s{0,3}(#{1,6})\s+(.*?)(?:\s+#+)?\s*$")
SETEXT_UNDERLINE = re.compile(r"^\s{0,3}(=+|-+)\s*$")
INLINE_LINK = re.compile(r"!?\[(?:[^\[\]]|\[[^\[\]]*\])*\]\(\s*(<[^>]*>|[^\s()]*(?:\([^\s()]*\)[^\s()]*)*)(?:\s+(?:\"[^\"]*\"|'[^']*'))?\s*\)")
REFERENCE_DEFINITION = re.compile(r"^\s{0,3}\[[^\]]+\]:\s*(<[^>]*>|\S+)")
HTML_ATTRIBUTE = re.compile(r"""\b(?:href|src)\s*=\s*(?:"([^"]*)"|'([^']*)')""", re.IGNORECASE)
HTML_ANCHOR = re.compile(r"""\b(?:id|name)\s*=\s*(?:"([^"]*)"|'([^']*)')""", re.IGNORECASE)
INLINE_CODE = re.compile(r"(`+)(?:.+?)\1")
HTML_COMMENT = re.compile(r"<!--.*?-->", re.DOTALL)
SCHEME = re.compile(r"^[A-Za-z][A-Za-z0-9+.-]*:")


def github_slug(heading: str) -> str:
    """Returns the anchor GitHub gives a heading (github-slugger): the rendered text in lower case, without
    punctuation and symbols, each space a hyphen."""
    text = heading
    text = re.sub(r"!\[([^\]]*)\]\([^)]*\)", "", text)  # images render no text
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", text)  # links render their text
    text = re.sub(r"\[([^\]]*)\]\[[^\]]*\]", r"\1", text)  # reference links too
    text = re.sub(r"<[^>]+>", "", text)  # inline HTML tags
    text = text.replace("`", "")
    text = re.sub(r"(\*\*|__|\*|~~)", "", text)  # emphasis markers; a lone _ inside a word stays (slugs keep _)
    text = re.sub(r"(?<!\w)_|_(?!\w)", "", text)
    text = text.strip().lower()
    kept = []
    for char in text:
        category = unicodedata.category(char)
        if char in "-_ " or category[0] in "LNM":
            kept.append(char)
    return "".join(kept).replace(" ", "-")


def markdown_lines(text: str) -> list[tuple[int, str]]:
    """Returns the lines that are not inside a fenced code block, with their 1-based numbers, HTML comments blanked."""
    text = HTML_COMMENT.sub(lambda match: "\n" * match.group(0).count("\n"), text)
    result: list[tuple[int, str]] = []
    fence: str | None = None
    for number, line in enumerate(text.splitlines(), start=1):
        match = FENCE.match(line)
        if fence is None and match:
            fence = match.group(1)
            continue
        if fence is not None:
            if match and match.group(1)[0] == fence[0] and len(match.group(1)) >= len(fence) and not line.strip()[len(match.group(1)):].strip():
                fence = None
            continue
        result.append((number, line))
    return result


def anchors_of(path: Path, cache: dict[Path, set[str]]) -> set[str]:
    """Returns the anchors a Markdown file defines: its headings (de-duplicated as GitHub does) and explicit ids."""
    if path in cache:
        return cache[path]
    anchors: set[str] = set()
    counts: dict[str, int] = {}
    lines = markdown_lines(path.read_text(encoding="utf-8"))
    previous = ""
    for index, (_, line) in enumerate(lines):
        heading = None
        match = ATX_HEADING.match(line)
        if match:
            heading = match.group(2)
        elif SETEXT_UNDERLINE.match(line) and previous.strip() and not previous.lstrip().startswith(("|", "-", "*", ">")) \
                and index > 0 and lines[index - 1][0] == lines[index][0] - 1 and set(line.strip()) == {"="}:
            heading = previous.strip()
        if heading is not None:
            slug = github_slug(heading)
            count = counts.get(slug, 0)
            anchors.add(slug if count == 0 else f"{slug}-{count}")
            counts[slug] = count + 1
        for attribute in HTML_ANCHOR.finditer(line):
            anchors.add(attribute.group(1) or attribute.group(2) or "")
        previous = line
    cache[path] = anchors
    return anchors


def inline_links(text: str, pos: int = 0, endpos: int | None = None) -> list[re.Match[str]]:
    """Returns the inline links and images of a line, outer before inner: a link's text can hold an image
    (`[![alt](image.png)](target)`), whose target is a link of its own. Group 1 of each match is its target, with
    positions in the whole line."""
    end = len(text) if endpos is None else endpos
    result: list[re.Match[str]] = []
    for match in INLINE_LINK.finditer(text, pos, end):
        result.append(match)
        text_start = match.start() + (2 if match.group(0).startswith("!") else 1)
        text_end = text.rfind("](", text_start, match.start(1))
        if text_end > text_start:
            result += inline_links(text, text_start, text_end)
    return result


def links_of(path: Path) -> list[tuple[int, str]]:
    """Returns the link targets of a Markdown file with their line numbers."""
    result: list[tuple[int, str]] = []
    # Indented (four-space) code blocks are read like prose: they cannot be told apart from indented list
    # continuations line by line, and the repository's code samples are fenced.
    for number, line in markdown_lines(path.read_text(encoding="utf-8")):
        code_free = INLINE_CODE.sub("", line)
        for match in inline_links(code_free):
            result.append((number, match.group(1).strip("<>")))
        definition = REFERENCE_DEFINITION.match(code_free)
        if definition:
            result.append((number, definition.group(1).strip("<>")))
        for match in HTML_ATTRIBUTE.finditer(code_free):
            result.append((number, match.group(1) if match.group(1) is not None else match.group(2)))
    return result


def known_paths() -> set[str]:
    """Returns the repository-relative paths of the files git tracks or would add, and of every folder above them."""
    output = subprocess.run(
        ["git", "-C", str(REPO_ROOT), "ls-files", "--cached", "--others", "--exclude-standard", "-z"],
        check=True, capture_output=True,
    ).stdout.decode("utf-8")
    paths: set[str] = set()
    for name in filter(None, output.split("\0")):
        if not (REPO_ROOT / name).exists():
            continue  # deleted in the working tree
        paths.add(name)
        parent = Path(name).parent
        while str(parent) != ".":
            paths.add(parent.as_posix())
            parent = parent.parent
    paths.add("")
    return paths


def check(files: list[Path], paths: set[str]) -> list[str]:
    """Returns one message per broken link in the given Markdown files."""
    problems: list[str] = []
    anchor_cache: dict[Path, set[str]] = {}
    for source in files:
        relative_source = source.relative_to(REPO_ROOT).as_posix()
        for number, target in links_of(source):
            if not target or SCHEME.match(target):
                continue
            location, _, fragment = target.partition("#")
            location = unquote(location.split("?", 1)[0])
            fragment = unquote(fragment)
            if location == "":
                candidates = [source]
            elif location.startswith("/"):
                candidates = [REPO_ROOT / location.lstrip("/")]
            else:
                candidates = [source.parent / location]
                generated = generated_location(relative_source)
                if generated is not None:
                    # A file of the context template links from where `dotnet new` writes it, or within the template.
                    candidates.insert(0, REPO_ROOT / generated.parent / location)
            keys = []
            for candidate in candidates:
                key = _normalize(candidate)
                keys.append(key)
                if key in paths:
                    break
            if key is None:
                problems.append(f"{relative_source}:{number}: {target}: points outside the repository")
                continue
            if key not in paths:
                problems.append(f"{relative_source}:{number}: {target}: no such file or folder ({' or '.join(k for k in keys if k)})")
                continue
            resolved = REPO_ROOT / key
            if fragment and resolved.suffix.lower() == ".md" and resolved.is_file():
                if fragment not in anchors_of(resolved, anchor_cache) and fragment.lower() not in anchors_of(resolved, anchor_cache):
                    problems.append(f"{relative_source}:{number}: {target}: no heading or id '#{fragment}' in {key}")
    return problems


def generated_location(relative_source: str) -> Path | None:
    """Returns where the context template writes a file of templates/carebridge-context/, or None for other files and
    for the template's own README."""
    prefix = TEMPLATE_ROOT + "/"
    if not relative_source.startswith(prefix) or "/" not in relative_source[len(prefix):]:
        return None
    return Path(relative_source[len(prefix):])


def _normalize(path: Path) -> str | None:
    """Returns the repository-relative POSIX path of a path ("" for the root), or None when it leaves the repository."""
    try:
        relative = path.relative_to(REPO_ROOT)
    except ValueError:
        return None
    parts: list[str] = []
    for part in relative.as_posix().split("/"):
        if part == "..":
            if not parts:
                return None
            parts.pop()
        elif part not in (".", ""):
            parts.append(part)
    return "/".join(parts)


def markdown_files(arguments: list[str], paths: set[str]) -> list[Path]:
    """Returns the Markdown files to check: those under the given files or folders, or all of them."""
    candidates = sorted(name for name in paths if name.lower().endswith(".md") and (REPO_ROOT / name).is_file())
    if not arguments:
        return [REPO_ROOT / name for name in candidates]
    selected: list[Path] = []
    for argument in arguments:
        prefix = Path(argument).resolve().relative_to(REPO_ROOT).as_posix()
        selected += [REPO_ROOT / name for name in candidates if name == prefix or name.startswith(prefix.rstrip("/") + "/") or prefix == "."]
    return sorted(set(selected))


def self_test() -> int:
    cases = {
        "3. Versioning": "3-versioning",
        "7. Planned v2 event catalog": "7-planned-v2-event-catalog",
        "Not verified against real Azure (out of scope)": "not-verified-against-real-azure-out-of-scope",
        "The `ProjectEvents` slice": "the-projectevents-slice",
        "§4 — Ingestion → evaluation": "4--ingestion--evaluation",
        "[Link](x.md) and **bold**": "link-and-bold",
        "snake_case_name": "snake_case_name",
        "C4 · Level 2: Containers": "c4--level-2-containers",
    }
    failures = [f"{text!r}: expected {expected!r}, got {github_slug(text)!r}" for text, expected in cases.items() if github_slug(text) != expected]
    sample = ("[a](b.md)\n```\n[skip](missing.md)\n```\n`[skip](code.md)` [c](d.md#e \"title\")\n[ref]: f.md\n<img src=\"g.png\">\n"
              "[![badge](h.svg)](i.md) [![alt](<j k.png> \"t\")](https://example.com)\n")
    with tempfile.TemporaryDirectory() as folder:
        temporary = Path(folder) / "sample.md"
        temporary.write_text(sample, encoding="utf-8")
        found = [target for _, target in links_of(temporary)]
    if found != ["b.md", "d.md#e", "f.md", "g.png", "i.md", "h.svg", "https://example.com", "j k.png"]:
        failures.append(f"links_of: got {found}")
    for failure in failures:
        print(f"self-test failed: {failure}", file=sys.stderr)
    print("self-test passed" if not failures else f"{len(failures)} self-test failure(s)")
    return 1 if failures else 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("paths", nargs="*", help="Markdown files or folders to check (default: the whole repository)")
    parser.add_argument("--self-test", action="store_true", help="test the anchor and link parsing, then exit")
    arguments = parser.parse_args()
    if arguments.self_test:
        return self_test()
    paths = known_paths()
    files = markdown_files(arguments.paths, paths)
    problems = check(files, paths)
    for problem in problems:
        print(problem)
    print(f"{len(files)} Markdown files checked, {len(problems)} broken link(s).", file=sys.stderr)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
