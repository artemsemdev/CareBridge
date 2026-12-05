"""Python-Markdown extension of the documentation site (#108, ADR-021): lists that start right after a paragraph.

The docs are written for GitHub, where a bullet list (or an ordered list that starts at 1) may follow a paragraph line
without a blank line in between, as CommonMark allows. Python-Markdown, which Zensical renders with, needs the blank
line and would otherwise print the items as part of the paragraph. This preprocessor adds the blank line, outside
fenced code and once per list. Nested lists indented by two or three spaces are handled by mdx_truly_sane_lists
(zensical.toml). scripts/docs/build-site.py puts this folder on the Python path of the build; `--self-test` there
covers this extension.
"""

from __future__ import annotations

import re

from markdown import Extension
from markdown.preprocessors import Preprocessor

LIST_ITEM = re.compile(r"^\s*(?:[-*+]|(\d{1,9})[.)])\s+\S")
FENCE = re.compile(r"^\s*(`{3,}|~{3,})")


class GitHubListsPreprocessor(Preprocessor):
    def run(self, lines: list[str]) -> list[str]:
        result: list[str] = []
        fence: str | None = None
        in_list = False
        previous = ""
        for line in lines:
            match = FENCE.match(line)
            if fence is not None:
                if match and match.group(1)[0] == fence[0] and len(match.group(1)) >= len(fence):
                    fence = None
            elif match:
                fence = match.group(1)
            else:
                item = LIST_ITEM.match(line)
                if not line.strip():
                    in_list = False
                elif item:
                    starts_list = item.group(1) is None or item.group(1) == "1"
                    if not in_list and starts_list and previous.strip():
                        result.append("")
                    in_list = True
            result.append(line)
            previous = line
        return result


class GitHubListsExtension(Extension):
    def extendMarkdown(self, md) -> None:
        # After the fenced code (25) and raw HTML blocks (20) are stashed, before the block parser.
        md.preprocessors.register(GitHubListsPreprocessor(md), "github_lists", 19)
        md.registerExtension(self)


def makeExtension(**kwargs) -> GitHubListsExtension:
    return GitHubListsExtension(**kwargs)
