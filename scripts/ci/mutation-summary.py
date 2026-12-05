#!/usr/bin/env python3
"""Summarizes the mutation test reports of Stryker.NET and StrykerJS (#95, test strategy layer 17).

    python3 scripts/ci/mutation-summary.py artifacts/mutation >> "$GITHUB_STEP_SUMMARY"
    python3 scripts/ci/mutation-summary.py --self-test

The argument is the folder with one subfolder per mutated project, each holding the JSON report Stryker writes
(reports/mutation-report.json, the mutation-testing-elements schema that both Strykers share):
artifacts/mutation/<Context>.Domain from scripts/ci/run-mutation.sh and artifacts/mutation/Frontend.features from
`pnpm test:mutation`. In the mutation workflow the subfolders are the downloaded artifacts, named mutation-<project>.

Prints a Markdown table with the mutation score of each project and of all *.Domain projects together, and the README
badge for that total. The score is the one Stryker reports: detected mutants (killed or timed out) over valid mutants
(detected, survived or not covered); mutants that do not compile and ignored mutants do not count.

Every *.Domain project must reach --minimum percent (default 60, ADR-019), the break threshold that Stryker.NET
already enforces; the check here also catches a missing report. Other projects (src/features) are a reported trend.
Uses only the Python standard library. Exit codes: 0 when every *.Domain project reaches the minimum, 1 otherwise.
"""

from __future__ import annotations

import argparse
import json
import sys
import tempfile
import urllib.parse
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DOMAIN_SUFFIX = ".Domain"
ARTIFACT_PREFIX = "mutation-"
REPORT_NAMES = ("mutation-report.json", "mutation.json")
DETECTED = ("Killed", "Timeout")
UNDETECTED = ("Survived", "NoCoverage")
BADGE_LABEL = "mutation score (domain)"
WORKFLOW_URL = "https://github.com/artemsemdev/CareBridge/actions/workflows/mutation.yml"


def count_statuses(report: Path) -> dict[str, int]:
    """Returns the number of mutants per status in a mutation-testing-elements JSON report."""
    counts: dict[str, int] = {}
    for file in json.loads(report.read_text(encoding="utf-8")).get("files", {}).values():
        for mutant in file.get("mutants", []):
            status = mutant.get("status", "Pending")
            counts[status] = counts.get(status, 0) + 1
    return counts


def score(counts: dict[str, int]) -> float | None:
    """Returns the mutation score in percent, or None when there is no valid mutant."""
    detected = sum(counts.get(s, 0) for s in DETECTED)
    valid = detected + sum(counts.get(s, 0) for s in UNDETECTED)
    return 100.0 * detected / valid if valid else None


def find_reports(root: Path) -> dict[str, Path]:
    """Returns the JSON report of each project folder under root, keyed by project name."""
    reports: dict[str, Path] = {}
    if not root.is_dir():
        return reports
    for folder in sorted(p for p in root.iterdir() if p.is_dir()):
        candidates = sorted(p for name in REPORT_NAMES for p in folder.rglob(name))
        if candidates:
            reports[folder.name.removeprefix(ARTIFACT_PREFIX)] = candidates[0]
    return reports


def expected_domains(contexts: Path) -> list[str]:
    """Returns the names of the *.Domain projects under src/Contexts."""
    return sorted(p.stem for p in contexts.glob(f"*/*{DOMAIN_SUFFIX}/*{DOMAIN_SUFFIX}.csproj"))


def badge_color(percent: float) -> str:
    """Stryker's own colors: green from the high threshold (80), orange from the low one (60), red below."""
    return "brightgreen" if percent >= 80 else "orange" if percent >= 60 else "red"


def badge(percent: float) -> str:
    """Returns the Markdown of the shields.io static badge for the README."""
    label = urllib.parse.quote(BADGE_LABEL.replace("-", "--"))
    message = urllib.parse.quote(f"{percent:.0f}%")
    return f"[![Mutation score](https://img.shields.io/badge/{label}-{message}-{badge_color(percent)})]({WORKFLOW_URL})"


def evaluate(root: Path, contexts: Path, minimum: float) -> tuple[bool, list[str]]:
    """Checks the *.Domain projects. Returns whether they pass and the Markdown lines of the summary."""
    reports = find_reports(root)
    names = sorted(set(reports) | set(expected_domains(contexts)), key=lambda n: (not n.endswith(DOMAIN_SUFFIX), n))
    lines = [f"### Mutation testing (`*.Domain` ≥ {minimum:g} %)", ""]
    if not names:
        lines.append("No mutation report and no `*.Domain` project: nothing to check.")
        return True, lines

    lines += [
        "| Project | Score | Killed | Timeout | Survived | No coverage | Not compiled | Ignored | Gate |",
        "|---|---:|---:|---:|---:|---:|---:|---:|---|",
    ]
    passed = True
    domain_totals: dict[str, int] = {}
    trend_totals: dict[str, int] = {}
    for name in names:
        gated = name.endswith(DOMAIN_SUFFIX)
        if name not in reports:
            passed &= not gated
            lines.append(f"| `{name}` | – | | | | | | | {'❌ no report' if gated else 'no report'} |")
            continue
        counts = count_statuses(reports[name])
        percent = score(counts)
        if gated:
            for status, count in counts.items():
                domain_totals[status] = domain_totals.get(status, 0) + count
            ok = percent is not None and percent >= minimum
            passed &= ok
            gate = "✅" if ok else "❌ below the gate"
        else:
            for status, count in counts.items():
                trend_totals[status] = trend_totals.get(status, 0) + count
            gate = "trend (not gated)"
        shown = "–" if percent is None else f"{percent:.1f} %"
        lines.append(
            f"| `{name}` | {shown} | {counts.get('Killed', 0)} | {counts.get('Timeout', 0)} | {counts.get('Survived', 0)} "
            f"| {counts.get('NoCoverage', 0)} | {counts.get('CompileError', 0) + counts.get('RuntimeError', 0)} "
            f"| {counts.get('Ignored', 0)} | {gate} |"
        )

    trend = score(trend_totals)
    if trend is not None:
        lines += ["", f"The other projects together (StrykerJS on `src/features`, a reported trend): **{trend:.1f} %**."]
    total = score(domain_totals)
    if total is not None:
        lines += [
            "",
            f"All `*.Domain` projects together: **{total:.1f} %**. README badge for this run "
            "(CONTRIBUTING.md, \"Mutation testing\"):",
            "",
            "```markdown",
            badge(total),
            "```",
        ]
    return passed, lines


def self_test() -> int:
    """Checks the summary against small synthetic reports."""

    def write(directory: Path, name: str, statuses: list[str]) -> None:
        folder = directory / "mutation" / name / "reports"
        folder.mkdir(parents=True)
        mutants = [{"id": str(i), "status": status} for i, status in enumerate(statuses)]
        report = {"schemaVersion": "2", "thresholds": {"high": 80, "low": 60}, "files": {"A.cs": {"mutants": mutants}}}
        (folder / "mutation-report.json").write_text(json.dumps(report), encoding="utf-8")

    def contexts(directory: Path, *domains: str) -> Path:
        root = directory / "contexts"
        root.mkdir()
        for name in domains:
            project = root / name.removesuffix(DOMAIN_SUFFIX) / name
            project.mkdir(parents=True)
            (project / f"{name}.csproj").write_text("<Project />")
        return root

    at_gate = ["Killed"] * 5 + ["Timeout"] + ["Survived"] * 3 + ["NoCoverage"]
    cases = [
        # (description, reports by folder name, domain projects on disk, expected result)
        ("nothing to check", {}, [], True),
        ("exactly at the gate (timeouts count as detected)", {"A.Domain": at_gate}, ["A.Domain"], True),
        ("below the gate", {"A.Domain": ["Killed"] * 5 + ["Survived"] * 5}, ["A.Domain"], False),
        (
            "compile errors and ignored mutants do not count",
            {"A.Domain": ["Killed"] * 6 + ["Survived"] * 4 + ["CompileError", "Ignored"] * 10},
            ["A.Domain"],
            True,
        ),
        ("artifact folder names lose their prefix", {"mutation-A.Domain": at_gate}, ["A.Domain"], True),
        ("a trend project below 60 % does not fail", {"A.Domain": at_gate, "Frontend.features": ["Survived"]}, ["A.Domain"], True),
        ("a domain project without a report fails", {"A.Domain": at_gate}, ["A.Domain", "B.Domain"], False),
        ("a report without valid mutants fails", {"A.Domain": ["CompileError"]}, ["A.Domain"], False),
    ]
    failures = 0
    for description, reports, domains, expected in cases:
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp)
            for name, statuses in reports.items():
                write(directory, name, statuses)
            (directory / "mutation").mkdir(exist_ok=True)
            passed, _ = evaluate(directory / "mutation", contexts(directory, *domains), 60.0)
        status = "ok" if passed == expected else "FAILED"
        failures += passed != expected
        print(f"{status}: {description} (passed={passed}, expected={expected})")

    expected_badge = (
        "[![Mutation score](https://img.shields.io/badge/mutation%20score%20%28domain%29-72%25-orange)]"
        f"({WORKFLOW_URL})"
    )
    badge_ok = badge(72.4) == expected_badge
    failures += not badge_ok
    print(f"{'ok' if badge_ok else 'FAILED'}: badge markdown ({badge(72.4)})")

    total = len(cases) + 1
    print(f"{total - failures}/{total} self-test cases passed")
    return 1 if failures else 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("root", nargs="?", type=Path, help="folder with one subfolder per mutated project")
    parser.add_argument("--minimum", type=float, default=60.0, help="minimum *.Domain mutation score (default 60)")
    parser.add_argument("--contexts", type=Path, default=REPO_ROOT / "src" / "Contexts", help=argparse.SUPPRESS)
    parser.add_argument("--self-test", action="store_true", help="run the script's own tests and exit")
    args = parser.parse_args()

    if args.self_test:
        return self_test()
    if args.root is None or not args.root.is_dir():
        print(f"error: report folder not found: {args.root}", file=sys.stderr)
        return 1

    passed, lines = evaluate(args.root, args.contexts, args.minimum)
    print("\n".join(lines))
    if not passed:
        print(f"::error::A *.Domain project is below {args.minimum:g} % mutation score or has no report (ADR-019).", file=sys.stderr)
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
