#!/usr/bin/env python3
"""Turns TRX test results into a Markdown summary for the GitHub Actions job summary (#44).

    python3 scripts/ci/trx-summary.py --title "Unit tests" artifacts/test-results/unit >> "$GITHUB_STEP_SUMMARY"
    python3 scripts/ci/trx-summary.py --fail-on-skipped artifacts/test-results/architecture

Arguments are TRX files or folders, searched recursively for *.trx. Prints one table row per TRX file (one per test
project, as scripts/ci/run-tests.sh names them), then the failed tests with their messages and the skipped tests
with their reasons. Uses only the Python standard library and needs no GitHub token or permissions.

Exit codes: 0 normally, also when tests failed ('dotnet test' already failed the step), and 1 with
--fail-on-skipped when any test was skipped (the architecture skip policy, test strategy §4.4).
"""

from __future__ import annotations

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
MAX_MESSAGE = 2000
MAX_LISTED = 50


@dataclass
class TestCase:
    name: str
    outcome: str
    message: str = ""
    stack: str = ""


@dataclass
class TrxFile:
    name: str
    passed: int = 0
    failed: int = 0
    skipped: int = 0
    other: int = 0
    seconds: float | None = None
    failures: list[TestCase] = field(default_factory=list)
    skips: list[TestCase] = field(default_factory=list)

    @property
    def total(self) -> int:
        return self.passed + self.failed + self.skipped + self.other


def parse_time(value: str | None) -> datetime | None:
    if not value:
        return None
    # TRX times have 7 fractional digits; older Pythons accept at most 6.
    value = re.sub(r"(\.\d{6})\d+", r"\1", value)
    try:
        return datetime.fromisoformat(value)
    except ValueError:
        return None


def text(element: ET.Element | None, path: str) -> str:
    if element is None:
        return ""
    found = element.find(path, NS)
    return (found.text or "").strip() if found is not None else ""


def read_trx(path: Path) -> TrxFile:
    root = ET.parse(path).getroot()
    result = TrxFile(name=path.stem)

    times = root.find("t:Times", NS)
    if times is not None:
        start, finish = parse_time(times.get("start")), parse_time(times.get("finish"))
        if start and finish:
            result.seconds = max((finish - start).total_seconds(), 0.0)

    for test in root.iterfind("t:Results/t:UnitTestResult", NS):
        outcome = test.get("outcome", "")
        output = test.find("t:Output", NS)
        case = TestCase(
            name=test.get("testName", "?"),
            outcome=outcome,
            message=text(output, "t:ErrorInfo/t:Message"),
            stack=text(output, "t:ErrorInfo/t:StackTrace"),
        )
        if outcome == "Passed":
            result.passed += 1
        elif outcome in ("Failed", "Error", "Timeout", "Aborted"):
            result.failed += 1
            result.failures.append(case)
        elif outcome == "NotExecuted":
            result.skipped += 1
            if not case.message:
                case.message = " ".join(text(output, "t:StdOut").split())
            result.skips.append(case)
        else:
            result.other += 1

    return result


def find_trx(paths: list[str]) -> list[Path]:
    files: list[Path] = []
    for raw in paths:
        path = Path(raw)
        if path.is_dir():
            files.extend(sorted(path.rglob("*.trx")))
        elif path.is_file():
            files.append(path)
    return files


def duration(seconds: float | None) -> str:
    if seconds is None:
        return "-"
    return f"{seconds:.1f} s" if seconds < 60 else f"{int(seconds // 60)} min {int(seconds % 60)} s"


def fence(value: str) -> str:
    value = value if len(value) <= MAX_MESSAGE else value[:MAX_MESSAGE] + "\n…"
    return "```text\n" + value.replace("```", "'''") + "\n```"


def cell(value: str) -> str:
    return value.replace("|", "\\|").replace("\n", " ")


def render(title: str, files: list[TrxFile]) -> str:
    lines = [f"### {title}", ""]
    if not files:
        lines += ["No test results (TRX files) were found. Check the test step's log.", ""]
        return "\n".join(lines)

    passed = sum(f.passed for f in files)
    failed = sum(f.failed for f in files)
    skipped = sum(f.skipped for f in files)
    total = sum(f.total for f in files)
    status = "**Failed**" if failed else "**Passed**"
    lines += [f"{status}: {passed} passed, {failed} failed, {skipped} skipped, {total} total.", ""]

    lines += ["| Test project | Passed | Failed | Skipped | Total | Duration |", "|---|--:|--:|--:|--:|--:|"]
    for f in files:
        lines.append(f"| `{f.name}` | {f.passed} | {f.failed} | {f.skipped} | {f.total} | {duration(f.seconds)} |")
    lines += [f"| **Total** | **{passed}** | **{failed}** | **{skipped}** | **{total}** | |", ""]

    failures = [(f.name, c) for f in files for c in f.failures]
    if failures:
        lines += [f"#### Failed tests ({len(failures)})", ""]
        for project, case in failures[:MAX_LISTED]:
            lines += [f"<details><summary><code>{cell(case.name)}</code> ({project})</summary>", ""]
            body = case.message + ("\n\n" + case.stack if case.stack else "")
            lines += [fence(body or "(no message)"), "", "</details>", ""]
        if len(failures) > MAX_LISTED:
            lines += [f"…and {len(failures) - MAX_LISTED} more. See the TRX artifact.", ""]

    skips = [(f.name, c) for f in files for c in f.skips]
    if skips:
        lines += [f"<details><summary>Skipped tests ({len(skips)})</summary>", ""]
        lines += ["| Test | Project | Reason |", "|---|---|---|"]
        for project, case in skips[:MAX_LISTED]:
            lines.append(f"| `{cell(case.name)}` | {project} | {cell(case.message) or '-'} |")
        if len(skips) > MAX_LISTED:
            lines.append(f"| …and {len(skips) - MAX_LISTED} more | | |")
        lines += ["", "</details>", ""]

    return "\n".join(lines)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="+", help="TRX files or folders that contain them")
    parser.add_argument("--title", default="Test results", help="heading of the summary")
    parser.add_argument("--fail-on-skipped", action="store_true", help="exit with 1 if any test was skipped")
    args = parser.parse_args()

    files = [read_trx(path) for path in find_trx(args.paths)]
    print(render(args.title, files))

    skipped = sum(f.skipped for f in files)
    if args.fail_on_skipped and skipped:
        print(f"{skipped} test(s) were skipped, and this suite must not skip any.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
