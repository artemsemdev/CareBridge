#!/usr/bin/env python3
"""Fails when a *.Domain project's line coverage is below the gate of test strategy §4.2 (#61).

    python3 scripts/ci/domain-coverage-gate.py artifacts/coverage/report/Cobertura.xml >> "$GITHUB_STEP_SUMMARY"
    python3 scripts/ci/domain-coverage-gate.py --self-test

The argument is the merged Cobertura report that ReportGenerator writes (one <package> per assembly). Every package
whose name ends in ".Domain" must have a line coverage of at least --minimum percent (default 80). The script also
fails when a src/Contexts/*/*.Domain project exists but its assembly is missing from the report, because a domain
project that no test runs has, in effect, no coverage. Prints a Markdown table for the job summary.

Uses only the Python standard library. Exit codes: 0 when every domain project meets the gate, 1 otherwise.
"""

from __future__ import annotations

import argparse
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
DOMAIN_SUFFIX = ".Domain"


def domain_coverage(report: Path) -> dict[str, tuple[int, int]]:
    """Returns covered and coverable line counts per *.Domain package of a Cobertura report."""
    result: dict[str, tuple[int, int]] = {}
    for package in ET.parse(report).getroot().iter("package"):
        name = package.get("name", "")
        if not name.endswith(DOMAIN_SUFFIX):
            continue
        # Class-level lines only: Cobertura repeats each method's lines under <methods>. A line can appear in more
        # than one class element (partial classes), so lines are counted once per file and line number.
        hits: dict[tuple[str, str], int] = {}
        for cls in package.iter("class"):
            for line in cls.findall("lines/line"):
                key = (cls.get("filename", cls.get("name", "")), line.get("number", ""))
                hits[key] = max(hits.get(key, 0), int(line.get("hits", "0")))
        coverable = len(hits)
        covered = sum(1 for count in hits.values() if count > 0)
        result[name] = (covered, coverable)
    return result


def expected_domains(contexts: Path) -> list[str]:
    """Returns the assembly names of the *.Domain projects under src/Contexts."""
    return sorted(p.stem for p in contexts.glob(f"*/*{DOMAIN_SUFFIX}/*{DOMAIN_SUFFIX}.csproj"))


def evaluate(report: Path, contexts: Path, minimum: float) -> tuple[bool, list[str]]:
    """Checks the gate. Returns whether it passed and the Markdown lines of the summary."""
    measured = domain_coverage(report)
    names = sorted(set(measured) | set(expected_domains(contexts)))
    lines = [f"### Domain coverage gate (≥ {minimum:g} % lines)", ""]
    if not names:
        lines.append("No `*.Domain` project exists yet; the gate checks nothing.")
        return True, lines

    lines += ["| Project | Lines covered | Line coverage | Gate |", "|---|---:|---:|---|"]
    passed = True
    for name in names:
        if name not in measured:
            passed = False
            lines.append(f"| `{name}` | – | not in the report | ❌ no test covers it |")
            continue
        covered, coverable = measured[name]
        percent = 100.0 * covered / coverable if coverable else 100.0
        ok = percent >= minimum
        passed &= ok
        lines.append(f"| `{name}` | {covered} / {coverable} | {percent:.1f} % | {'✅' if ok else '❌ below the gate'} |")
    return passed, lines


def self_test() -> int:
    """Checks the gate against small synthetic reports."""

    def report(directory: Path, packages: dict[str, list[int]]) -> Path:
        root = ET.Element("coverage")
        container = ET.SubElement(root, "packages")
        for name, hits in packages.items():
            classes = ET.SubElement(ET.SubElement(container, "package", name=name), "classes")
            cls = ET.SubElement(classes, "class", name="C", filename=f"{name}/C.cs")
            # The method repeats its lines, as coverlet and ReportGenerator write them; they must not count twice.
            method_lines = ET.SubElement(ET.SubElement(ET.SubElement(cls, "methods"), "method", name="M"), "lines")
            lines = ET.SubElement(cls, "lines")
            for number, count in enumerate(hits, start=1):
                ET.SubElement(method_lines, "line", number=str(number), hits=str(count))
                ET.SubElement(lines, "line", number=str(number), hits=str(count))
        path = directory / "Cobertura.xml"
        ET.ElementTree(root).write(path)
        return path

    def context(directory: Path, *domains: str) -> Path:
        for name in domains:
            project = directory / "contexts" / name.removesuffix(DOMAIN_SUFFIX) / name
            project.mkdir(parents=True)
            (project / f"{name}.csproj").write_text("<Project />")
        (directory / "contexts").mkdir(exist_ok=True)
        return directory / "contexts"

    cases = [
        # (description, packages in the report, domain projects on disk, expected result)
        ("no domain project", {"CareBridge.Bff": [0, 0]}, [], True),
        ("exactly at the gate", {"A.Domain": [1] * 8 + [0] * 2}, ["A.Domain"], True),
        ("below the gate", {"A.Domain": [1] * 7 + [0] * 3}, ["A.Domain"], False),
        ("non-domain packages are ignored", {"A.Domain": [1] * 9 + [0], "A.Api": [0] * 10}, ["A.Domain"], True),
        ("one of two below the gate", {"A.Domain": [1] * 10, "B.Domain": [0] * 10}, ["A.Domain", "B.Domain"], False),
        ("domain project missing from the report", {"A.Domain": [1] * 10}, ["A.Domain", "B.Domain"], False),
    ]
    failures = 0
    for description, packages, domains, expected in cases:
        with tempfile.TemporaryDirectory() as temp:
            directory = Path(temp)
            passed, _ = evaluate(report(directory, packages), context(directory, *domains), 80.0)
        status = "ok" if passed == expected else "FAILED"
        failures += passed != expected
        print(f"{status}: {description} (passed={passed}, expected={expected})")
    print(f"{len(cases) - failures}/{len(cases)} self-test cases passed")
    return 1 if failures else 0


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("report", nargs="?", type=Path, help="merged Cobertura report")
    parser.add_argument("--minimum", type=float, default=80.0, help="minimum line coverage in percent (default 80)")
    parser.add_argument("--contexts", type=Path, default=REPO_ROOT / "src" / "Contexts", help=argparse.SUPPRESS)
    parser.add_argument("--self-test", action="store_true", help="run the script's own tests and exit")
    args = parser.parse_args()

    if args.self_test:
        return self_test()
    if args.report is None or not args.report.is_file():
        print(f"error: Cobertura report not found: {args.report}", file=sys.stderr)
        return 1

    passed, lines = evaluate(args.report, args.contexts, args.minimum)
    print("\n".join(lines))
    if not passed:
        print(f"::error::A *.Domain project is below {args.minimum:g} % line coverage (test strategy §4.2).", file=sys.stderr)
    return 0 if passed else 1


if __name__ == "__main__":
    sys.exit(main())
